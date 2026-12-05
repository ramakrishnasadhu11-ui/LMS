using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.DTO;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.Services
{
    public sealed class InspectionNotificationDispatcher : IInspectionNotificationDispatcher
    {
        private const string InspectionType = "Inspection";
        private readonly INotificationOutboxService _outbox;
        private readonly IStoreConfigurationProvider _storeConfigurationProvider;
        private readonly IInspectionNotificationDataReader _dataReader;
        private readonly IMasterEmailSender _emailSender;
        private readonly ILogger<InspectionNotificationDispatcher> _logger;
        private readonly Func<int, TimeSpan> _renewalIntervalFactory;

        public InspectionNotificationDispatcher(
            INotificationOutboxService outbox,
            IStoreConfigurationProvider storeConfigurationProvider,
            IInspectionNotificationDataReader dataReader,
            IMasterEmailSender emailSender,
            ILogger<InspectionNotificationDispatcher> logger = null,
            Func<int, TimeSpan> renewalIntervalFactory = null)
        {
            _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
            _storeConfigurationProvider = storeConfigurationProvider ?? throw new ArgumentNullException(nameof(storeConfigurationProvider));
            _dataReader = dataReader ?? throw new ArgumentNullException(nameof(dataReader));
            _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
            _logger = logger;
            _renewalIntervalFactory = renewalIntervalFactory ?? DefaultRenewalInterval;
        }

        public async Task<bool> DispatchAsync(string tenantName, string storeCode, long notificationId, int leaseSeconds = 300, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(tenantName) || string.IsNullOrWhiteSpace(storeCode)) return false;
            if (leaseSeconds > 0 && leaseSeconds < NotificationOutboxService.MinimumInspectionLeaseSeconds)
            {
                throw new ArgumentOutOfRangeException(nameof(leaseSeconds), leaseSeconds, $"Inspection leases must be at least {NotificationOutboxService.MinimumInspectionLeaseSeconds} seconds to cover the SMTP timeout.");
            }

            NotificationOutboxDto claimed = null;
            try
            {
                claimed = await _outbox.ClaimInspectionAsync(tenantName.Trim(), storeCode.Trim(), notificationId, leaseSeconds, cancellationToken);
                if (claimed == null || !string.Equals(claimed.NotificationType, InspectionType, StringComparison.OrdinalIgnoreCase)) return false;
                _logger?.LogInformation(
                    "Inspection notification claimed successfully. OutboxId: {OutboxId}, TenantName: {TenantName}, StoreCode: {StoreCode}, OrderNo: {OrderNo}.",
                    claimed.Id,
                    claimed.TenantName,
                    claimed.StoreCode,
                    claimed.OrderNo);

                var configurationJson = await _storeConfigurationProvider.GetConfigurationJsonAsync(claimed.TenantName, claimed.StoreCode, cancellationToken);
                var recipients = ResolveRecipients(configurationJson);
                if (recipients.Count == 0)
                {
                    await MarkFailedSafelyAsync(claimed, "No valid inspection notification recipients are configured.", cancellationToken);
                    return false;
                }

                var recipientSnapshot = recipients.Select(x => new NotificationOutboxRecipientDto
                {
                    RecipientEmail = x,
                    RecipientKey = x.ToLowerInvariant(),
                    RecipientRole = null,
                    MaxAttempts = 3
                }).ToList();
                var trackedRecipients = await _outbox.InitializeInspectionRecipientsAsync(claimed.Id, claimed.TenantName, claimed.StoreCode, recipientSnapshot, cancellationToken);
                if (trackedRecipients.Count == 0)
                {
                    await MarkFailedSafelyAsync(claimed, "No valid inspection notification recipients are configured.", cancellationToken);
                    return false;
                }

                var data = await _dataReader.GetAsync(claimed.TenantName, claimed.StoreCode, claimed.OrderNo, cancellationToken);
                if (data == null)
                {
                    await MarkFailedSafelyAsync(claimed, "Inspection order data could not be found.", cancellationToken);
                    return false;
                }

                var subject = $"Garment Processing Instructions – Order {data.OrderNo}";
                var body = BuildBody(claimed.StoreCode, data);
                foreach (var recipient in trackedRecipients.Where(x => !string.Equals(x.Status, NotificationOutboxService.Sent, StringComparison.OrdinalIgnoreCase)))
                {
                    if (await _outbox.RenewInspectionClaimAsync(claimed.TenantName, claimed.StoreCode, claimed.Id, claimed.ClaimToken, leaseSeconds, cancellationToken) == null)
                    {
                        _logger?.LogWarning("Inspection notification {NotificationId} lost parent ownership before recipient delivery.", claimed.Id);
                        return false;
                    }
                    var recipientClaim = await _outbox.ClaimInspectionRecipientAsync(claimed.Id, claimed.TenantName, claimed.StoreCode, recipient.Id, leaseSeconds, cancellationToken);
                    if (recipientClaim == null) continue;
                    if (string.IsNullOrWhiteSpace(recipientClaim.ClaimToken))
                    {
                        LogRecipientOwnershipLost(claimed, recipientClaim, "ClaimedWithoutToken");
                        return false;
                    }
                    try
                    {
                        if (!await SendWithRenewalAsync(claimed, recipientClaim, subject, body, leaseSeconds, cancellationToken))
                        {
                            return false;
                        }
                        if (await _outbox.MarkInspectionRecipientSentAsync(claimed.Id, claimed.TenantName, claimed.StoreCode, recipientClaim.Id, recipientClaim.ClaimToken, cancellationToken) == null)
                        {
                            LogRecipientOwnershipLost(claimed, recipientClaim, "Sent");
                            return false;
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        return false;
                    }
                    catch (Exception recipientException)
                    {
                        var message = recipientException is SmtpException ? "SMTP delivery failed." : "Inspection recipient delivery failed.";
                        await MarkRecipientFailedSafelyAsync(claimed, recipientClaim, message, cancellationToken);
                        await AggregateRecipientFailureAsync(claimed, message, cancellationToken);
                        return false;
                    }
                }

                var finalRecipients = await _outbox.GetInspectionRecipientsAsync(claimed.Id, claimed.TenantName, claimed.StoreCode, cancellationToken);
                if (finalRecipients.Count == 0 || finalRecipients.Any(x => !string.Equals(x.Status, NotificationOutboxService.Sent, StringComparison.OrdinalIgnoreCase)))
                {
                    return false;
                }

                var sent = await _outbox.MarkInspectionSentAsync(claimed.TenantName, claimed.StoreCode, claimed.Id, claimed.ClaimToken, cancellationToken);
                if (sent == null)
                {
                    _logger?.LogWarning("Inspection notification {NotificationId} could not be marked Sent because ownership was lost.", claimed.Id);
                    return false;
                }
                _logger?.LogInformation(
                    "Inspection notification dispatch completed successfully. OutboxId: {OutboxId}, TenantName: {TenantName}, StoreCode: {StoreCode}, OrderNo: {OrderNo}.",
                    claimed.Id,
                    claimed.TenantName,
                    claimed.StoreCode,
                    claimed.OrderNo);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
                _logger?.LogError(
                    ex,
                    "Inspection notification dispatch failed. OutboxId: {OutboxId}, TenantName: {TenantName}, StoreCode: {StoreCode}, OrderNo: {OrderNo}.",
                    claimed?.Id ?? notificationId,
                    claimed?.TenantName ?? tenantName,
                    claimed?.StoreCode ?? storeCode,
                    claimed?.OrderNo);
                if (claimed != null)
                {
                    var message = ex is SmtpException ? "SMTP delivery failed." : "Inspection notification delivery failed.";
                    await MarkFailedSafelyAsync(claimed, message, cancellationToken);
                }
                return false;
            }
        }

        private async Task<bool> SendWithRenewalAsync(NotificationOutboxDto claimed, NotificationOutboxRecipientDto recipient, string subject, string body, int leaseSeconds, CancellationToken cancellationToken)
        {
            using var operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var ownershipLost = 0;
            var renewalTask = RenewWhileSendingAsync(
                claimed,
                recipient,
                leaseSeconds,
                operationCancellation,
                () =>
                {
                    Interlocked.Exchange(ref ownershipLost, 1);
                    operationCancellation.Cancel();
                });
            Exception sendException = null;
            try
            {
                if (operationCancellation.IsCancellationRequested)
                {
                    return false;
                }

                await _emailSender.SendAsync(claimed.TenantName, claimed.StoreCode, recipient.RecipientEmail, subject, body, operationCancellation.Token);
            }
            catch (Exception ex)
            {
                sendException = ex;
            }

            operationCancellation.Cancel();
            try
            {
                await renewalTask;
            }
            catch (OperationCanceledException) when (operationCancellation.IsCancellationRequested)
            {
            }
            catch (Exception renewalException)
            {
                _logger?.LogError(renewalException, "Inspection notification {NotificationId} lease renewal failed.", claimed.Id);
                Interlocked.Exchange(ref ownershipLost, 1);
            }

            if (Volatile.Read(ref ownershipLost) != 0)
            {
                return false;
            }

            if (sendException != null) throw sendException;
            return true;
        }

        private async Task RenewWhileSendingAsync(NotificationOutboxDto claimed, NotificationOutboxRecipientDto recipient, int leaseSeconds, CancellationTokenSource operationCancellation, Action ownershipLost)
        {
            var interval = _renewalIntervalFactory(leaseSeconds);
            if (interval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(interval));
            using var timer = new PeriodicTimer(interval);
            try
            {
                while (await timer.WaitForNextTickAsync(operationCancellation.Token))
                {
                    var parent = await _outbox.RenewInspectionClaimAsync(claimed.TenantName, claimed.StoreCode, claimed.Id, claimed.ClaimToken, leaseSeconds, operationCancellation.Token);
                    var child = await _outbox.RenewInspectionRecipientClaimAsync(claimed.Id, claimed.TenantName, claimed.StoreCode, recipient.Id, recipient.ClaimToken, leaseSeconds, operationCancellation.Token);
                    if (parent == null || child == null)
                    {
                        ownershipLost();
                        return;
                    }
                }
            }
            catch (OperationCanceledException) when (operationCancellation.IsCancellationRequested)
            {
            }
            catch
            {
                ownershipLost();
                operationCancellation.Cancel();
                throw;
            }
        }

        private async Task AggregateRecipientFailureAsync(NotificationOutboxDto claimed, string message, CancellationToken cancellationToken)
        {
            var recipients = await _outbox.GetInspectionRecipientsAsync(claimed.Id, claimed.TenantName, claimed.StoreCode, cancellationToken);
            if (recipients.Any(x => string.Equals(x.Status, NotificationOutboxService.Failed, StringComparison.OrdinalIgnoreCase) && x.AttemptCount >= x.MaxAttempts))
            {
                await MarkTerminalFailedSafelyAsync(claimed, message, cancellationToken);
            }
            else
            {
                await MarkFailedSafelyAsync(claimed, message, cancellationToken);
            }
        }

        private async Task<bool> MarkTerminalFailedSafelyAsync(NotificationOutboxDto claimed, string message, CancellationToken cancellationToken)
        {
            try
            {
                var failed = await _outbox.MarkInspectionTerminalFailedAsync(claimed.TenantName, claimed.StoreCode, claimed.Id, claimed.ClaimToken, message, cancellationToken);
                if (failed == null)
                {
                    _logger?.LogWarning("Inspection notification {NotificationId} could not be marked terminal Failed because ownership was lost.", claimed.Id);
                    return false;
                }
                return true;
            }
            catch (Exception statusException)
            {
                _logger?.LogError(statusException, "Failed to mark Inspection notification {NotificationId} terminal Failed.", claimed.Id);
                return false;
            }
        }

        private async Task<bool> MarkRecipientFailedSafelyAsync(NotificationOutboxDto claimed, NotificationOutboxRecipientDto recipient, string message, CancellationToken cancellationToken)
        {
            try
            {
                var failed = await _outbox.MarkInspectionRecipientFailedAsync(claimed.Id, claimed.TenantName, claimed.StoreCode, recipient.Id, recipient.ClaimToken, message, cancellationToken);
                if (failed == null)
                {
                    LogRecipientOwnershipLost(claimed, recipient, "Failed");
                    return false;
                }

                return true;
            }
            catch (Exception statusException)
            {
                _logger?.LogError(statusException, "Failed to update Inspection recipient {RecipientId} after delivery failure.", recipient.Id);
                return false;
            }
        }

        private void LogRecipientOwnershipLost(NotificationOutboxDto claimed, NotificationOutboxRecipientDto recipient, string attemptedStatus)
        {
            var leaseState = recipient.LockedUntilUtc.HasValue
                ? (recipient.LockedUntilUtc.Value <= DateTime.UtcNow ? "Expired" : "Active")
                : "Unset";

            _logger?.LogWarning(
                "Inspection recipient update lost ownership. RecipientId: {RecipientId}, NotificationId: {NotificationId}, TenantName: {TenantName}, StoreCode: {StoreCode}, Status: {Status}, AttemptedStatus: {AttemptedStatus}, LeaseState: {LeaseState}.",
                recipient.Id,
                claimed.Id,
                claimed.TenantName,
                claimed.StoreCode,
                recipient.Status,
                attemptedStatus,
                leaseState);
        }
        private async Task<bool> MarkFailedSafelyAsync(NotificationOutboxDto claimed, string message, CancellationToken cancellationToken)
        {
            try
            {
                var failed = await _outbox.MarkInspectionFailedAsync(claimed.TenantName, claimed.StoreCode, claimed.Id, claimed.ClaimToken, message, cancellationToken);
                if (failed == null)
                {
                    _logger?.LogWarning("Inspection notification {NotificationId} could not be marked Failed because ownership was lost.", claimed.Id);
                    return false;
                }

                return true;
            }
            catch (Exception statusException)
            {
                _logger?.LogError(statusException, "Failed to update Inspection notification {NotificationId} after processing failure.", claimed.Id);
                return false;
            }
        }

        public static IReadOnlyList<string> ResolveRecipients(string configurationJson)
        {
            if (string.IsNullOrWhiteSpace(configurationJson)) return Array.Empty<string>();
            try
            {
                using var document = JsonDocument.Parse(configurationJson);
                var recipients = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                const string processingTeamKey = "ProcessingTeamEmail";
                if (document.RootElement.TryGetProperty(processingTeamKey, out var value))
                {
                    AddEmail(recipients, value.GetString());
                }
                return recipients.ToList();
            }
            catch (JsonException)
            {
                return Array.Empty<string>();
            }
        }

        private static void AddEmail(ISet<string> recipients, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            try
            {
                recipients.Add(new MailAddress(value.Trim()).Address);
            }
            catch (FormatException)
            {
            }
        }

        public static string BuildBody(string storeCode, InspectionNotificationData data)
        {
            var builder = new StringBuilder();
            var garments = data.Garments ?? Array.Empty<InspectionGarmentData>();
            builder.Append("<div style=\"font-family:Arial,sans-serif;color:#1f2937;line-height:1.5;max-width:760px;margin:0 auto;\">");
            builder.Append("<h2 style=\"color:#1f4e79;margin-bottom:4px;\">Garment Processing Instructions</h2>");
            builder.Append("<p style=\"margin-top:0;\"><strong>Store:</strong> ").Append(Html(data.StoreName ?? storeCode)).Append("</p>");
            builder.Append("<p><strong>Order:</strong> ").Append(Html(data.OrderNo));
            if (data.OrderDate.HasValue) builder.Append(" &nbsp; <strong>Order date:</strong> ").Append(data.OrderDate.Value.ToString("yyyy-MM-dd"));
            builder.Append("</p>");
            AppendField(builder, "Customer", data.CustomerName);
            AppendField(builder, "Service type", data.ServiceType);
            builder.Append("<p><strong>Total garments:</strong> ").Append(data.TotalGarmentCount > 0 ? data.TotalGarmentCount.ToString() : garments.Count.ToString()).Append("</p>");
            builder.Append("<p style=\"background:#eef6ff;padding:12px;border-left:4px solid #1f4e79;\"><strong>Hello Processing Team,</strong><br><br>The following garments have been inspected. Please carefully review the individual garment conditions and special handling instructions before starting processing.<br><br>Follow the instructions for each garment separately to avoid damage or incorrect treatment.</p>");

            var groups = garments
                .Select((garment, index) => new { garment, index })
                .GroupBy(x => $"{x.garment.ServiceType}\u001f{x.garment.Category}\u001f{x.garment.ItemName}")
                .ToList();
            for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
            {
                var group = groups[groupIndex].Select(x => x.garment).ToList();
                var first = group[0];
                var garmentName = FirstValue(first.ItemName, first.Category, "Garment");
                builder.Append("<section style=\"border:1px solid #d1d5db;border-radius:6px;padding:16px;margin:18px 0;\">");
                builder.Append("<h3 style=\"color:#1f4e79;margin-top:0;\">GARMENT ").Append(groupIndex + 1).Append(" – ").Append(Html(garmentName.ToUpperInvariant())).Append("</h3>");
                for (var pieceIndex = 0; pieceIndex < group.Count; pieceIndex++)
                {
                    var garment = group[pieceIndex];
                    builder.Append("<div style=\"border-top:1px solid #e5e7eb;padding-top:12px;margin-top:12px;\"><strong>Piece ").Append(garment.PieceNo > 0 ? garment.PieceNo.ToString() : (pieceIndex + 1).ToString()).Append(" of ").Append(group.Count).Append("</strong>");
                    AppendField(builder, "Brand", garment.BrandName);
                    AppendField(builder, "Primary colour", garment.PrimaryColor);
                    AppendField(builder, "Secondary colour", garment.SecondaryColor);
                    AppendField(builder, "Pattern", garment.Pattern);
                    builder.Append("<div style=\"background:#fff4e5;border-left:4px solid #d97706;padding:10px;margin-top:10px;\"><strong>EXISTING CONDITION – ATTENTION REQUIRED</strong>");
                    if (string.IsNullOrWhiteSpace(garment.ExistingDefects))
                    {
                        builder.Append("<p>No existing defects recorded during inspection.</p>");
                    }
                    else
                    {
                        AppendList(builder, garment.ExistingDefects);
                    }
                    AppendField(builder, "Remarks", garment.DefectRemarks);
                    builder.Append("</div>");
                    AppendInstructions(builder, garment.SpecialInstructions);
                    AppendAttention(builder, garment);
                    builder.Append("</div>");
                }
                builder.Append("</section>");
            }
            builder.Append("<p style=\"background:#f3f4f6;padding:12px;\"><strong>Please review the inspection details carefully before processing each garment.</strong><br><br>If any existing defect, fabric condition or special instruction requires clarification, contact the store team before proceeding.<br><br>Thank you,<br>Laundry Operations Team</p></div>");
            return builder.ToString();
        }

        private static void AppendField(StringBuilder builder, string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) builder.Append("<p style=\"margin:4px 0;\"><strong>").Append(Html(label)).Append(":</strong> ").Append(Html(value)).Append("</p>");
        }

        private static void AppendList(StringBuilder builder, string value)
        {
            builder.Append("<ul>");
            foreach (var item in SplitValues(value)) builder.Append("<li>").Append(Html(item)).Append("</li>");
            builder.Append("</ul>");
        }

        private static void AppendInstructions(StringBuilder builder, string value)
        {
            var instructions = SplitValues(value);
            if (instructions.Count == 0) return;
            builder.Append("<div style=\"margin-top:10px;\"><strong>SPECIAL HANDLING INSTRUCTIONS</strong><ul>");
            foreach (var instruction in instructions) builder.Append("<li>").Append(Html(instruction)).Append("</li>");
            builder.Append("</ul>");
            var custom = instructions.Where(x => !IsSupportedInstruction(x)).ToList();
            if (custom.Count > 0)
            {
                builder.Append("<strong>Custom instruction/notes</strong><ul>");
                foreach (var note in custom) builder.Append("<li>").Append(Html(note)).Append("</li>");
                builder.Append("</ul>");
            }
            builder.Append("</div>");
        }

        private static void AppendAttention(StringBuilder builder, InspectionGarmentData garment)
        {
            var reminders = new List<string>();
            foreach (var instruction in SplitValues(garment.SpecialInstructions))
            {
                var normalized = instruction.Trim().ToLowerInvariant();
                if (normalized.Contains("handle with care")) reminders.Add("Avoid unnecessary rough handling during loading, unloading and finishing.");
                else if (normalized.Contains("gentle wash")) reminders.Add("Follow an appropriate gentle-care process.");
                else if (normalized.Contains("do not bleach")) reminders.Add("Do not use bleach.");
                else if (normalized.Contains("low heat ironing")) reminders.Add("Follow the low-heat ironing instruction.");
                else if (normalized.Contains("do not tumble dry")) reminders.Add("Do not use tumble drying.");
                else if (normalized.Contains("separate wash")) reminders.Add("Keep the garment separate during washing.");
                else if (normalized.Contains("colour protection") || normalized.Contains("color protection")) reminders.Add("Follow appropriate colour-protection procedures.");
                else if (normalized.Contains("extra stain care")) reminders.Add("Pay additional attention to recorded stains.");
            }
            var defects = (garment.ExistingDefects ?? string.Empty).ToLowerInvariant();
            if (defects.Contains("tear")) reminders.Add("Avoid unnecessary mechanical stress around the damaged area.");
            if (reminders.Count == 0) return;
            builder.Append("<div style=\"background:#fff7ed;border-left:4px solid #ea580c;padding:10px;margin-top:10px;\"><strong>ATTENTION DURING PROCESSING</strong><ul>");
            foreach (var reminder in reminders.Distinct(StringComparer.OrdinalIgnoreCase)) builder.Append("<li>").Append(Html(reminder)).Append("</li>");
            builder.Append("</ul></div>");
        }

        private static List<string> SplitValues(string value)
            => (value ?? string.Empty).Split(new[] { '\r', '\n', ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

        private static bool IsSupportedInstruction(string value)
            => new[] { "handle with care", "gentle wash", "do not bleach", "low heat ironing", "do not tumble dry", "separate wash", "colour protection", "color protection", "extra stain care" }.Any(x => value.Trim().Equals(x, StringComparison.OrdinalIgnoreCase));

        private static string FirstValue(params string[] values) => values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? string.Empty;

        private static string Html(string value) => System.Net.WebUtility.HtmlEncode(value ?? string.Empty);

        private static TimeSpan DefaultRenewalInterval(int leaseSeconds)
            => TimeSpan.FromSeconds(Math.Max(1, (leaseSeconds <= 0 ? 300 : Math.Min(leaseSeconds, 3600)) / 3));
    }
}
