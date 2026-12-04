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

                var subject = $"Garment inspection required - Order {data.OrderNo}";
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
                    try
                    {
                        if (!await SendWithRenewalAsync(claimed, recipientClaim, subject, body, leaseSeconds, cancellationToken))
                        {
                            return false;
                        }
                        if (await _outbox.MarkInspectionRecipientSentAsync(claimed.Id, claimed.TenantName, claimed.StoreCode, recipientClaim.Id, recipientClaim.ClaimToken, cancellationToken) == null)
                        {
                            _logger?.LogWarning("Inspection recipient {RecipientId} lost ownership before Sent update.", recipientClaim.Id);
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
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception ex)
            {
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
            var renewalTask = RenewWhileSendingAsync(claimed, recipient, leaseSeconds, operationCancellation, () => Interlocked.Exchange(ref ownershipLost, 1));
            Exception sendException = null;
            try
            {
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
                        operationCancellation.Cancel();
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
                    _logger?.LogWarning("Inspection recipient {RecipientId} could not be marked Failed because ownership was lost.", recipient.Id);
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

        internal static IReadOnlyList<string> ResolveRecipients(string configurationJson)
        {
            if (string.IsNullOrWhiteSpace(configurationJson)) return Array.Empty<string>();
            try
            {
                using var document = JsonDocument.Parse(configurationJson);
                var recipients = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in new[] { "StoreAdminEmail", "StoreManagerEmail", "ProcessingTeamEmail" })
                {
                    if (document.RootElement.TryGetProperty(key, out var value))
                    {
                        AddEmail(recipients, value.GetString());
                    }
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

        internal static string BuildBody(string storeCode, InspectionNotificationData data)
        {
            var builder = new StringBuilder();
            builder.Append("<h2>Garment inspection notification</h2>");
            builder.Append("<p>Order: ").Append(Html(data.OrderNo)).Append("</p>");
            builder.Append("<p>Store: ").Append(Html(storeCode)).Append("</p>");
            builder.Append("<p>Customer/order reference: ").Append(Html(data.CustomerReference)).Append("</p>");
            builder.Append("<h3>Inspection details</h3><ul>");
            foreach (var garment in data.Garments ?? Array.Empty<InspectionGarmentData>())
            {
                builder.Append("<li>Piece ").Append(garment.PieceNo).Append(": ")
                    .Append(Html(garment.ItemName)).Append(" ")
                    .Append(Html(garment.BrandName)).Append(" ")
                    .Append(Html(garment.PrimaryColor)).Append(" ")
                    .Append(Html(garment.Pattern)).Append("; defects: ")
                    .Append(Html(garment.ExistingDefects)).Append(" ")
                    .Append(Html(garment.DefectRemarks)).Append("; instructions: ")
                    .Append(Html(garment.SpecialInstructions)).Append("</li>");
            }
            builder.Append("</ul>");
            return builder.ToString();
        }

        private static string Html(string value) => System.Net.WebUtility.HtmlEncode(value ?? string.Empty);

        private static TimeSpan DefaultRenewalInterval(int leaseSeconds)
            => TimeSpan.FromSeconds(Math.Max(1, (leaseSeconds <= 0 ? 300 : Math.Min(leaseSeconds, 3600)) / 3));
    }
}
