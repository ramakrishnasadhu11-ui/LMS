using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.BusinessSerive.Services;
using LMS.Master.DTO;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mail;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class InspectionNotificationDispatcherTests
    {
        [Fact]
        public async Task DispatchAsync_ResolvesAndDeduplicatesConfiguredRecipients()
        {
            var outbox = new FakeOutbox(new NotificationOutboxDto
            {
                Id = 7,
                TenantName = "tenant-a",
                StoreCode = "store-1",
                OrderNo = "ORD-7",
                NotificationType = "Inspection",
                ClaimToken = "claim-7"
            });
            var sender = new FakeEmailSender();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\",\"StoreManagerEmail\":\"admin@example.test\",\"ProcessingTeamEmail\":\"processing@example.test\"}"), sender);

            var result = await dispatcher.DispatchAsync("tenant-a", "store-1", 7);

            Assert.True(result);
            Assert.Equal(new[] { "admin@example.test", "processing@example.test" }, sender.Recipients);
            Assert.Equal("Sent", outbox.LastStatus);
        }

        [Fact]
        public async Task DispatchAsync_MissingRecipients_MarksFailedWithoutSending()
        {
            var outbox = CreateOutbox();
            var sender = new FakeEmailSender();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{}"), sender);

            var result = await dispatcher.DispatchAsync("tenant-a", "store-1", 7);

            Assert.False(result);
            Assert.Empty(sender.Recipients);
            Assert.Equal("No valid inspection notification recipients are configured.", outbox.LastError);
        }

        [Fact]
        public async Task DispatchAsync_SendsInspectionEmailAndMarksSent()
        {
            var outbox = CreateOutbox();
            var sender = new FakeEmailSender();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), sender);

            var result = await dispatcher.DispatchAsync("tenant-a", "store-1", 7);

            Assert.True(result);
            Assert.Equal("Sent", outbox.LastStatus);
            Assert.Contains("ORD-7", sender.Body);
            Assert.Contains("store-1", sender.Body);
            Assert.Contains("Loose button", sender.Body);
        }

        [Fact]
        public async Task DispatchAsync_SmtpFailure_MarksFailedWithNonSensitiveError()
        {
            var outbox = CreateOutbox();
            var sender = new FakeEmailSender { Exception = new SmtpException("password must not be persisted") };
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), sender);

            var result = await dispatcher.DispatchAsync("tenant-a", "store-1", 7);

            Assert.False(result);
            Assert.Equal("SMTP delivery failed.", outbox.LastError);
            Assert.DoesNotContain("password", outbox.LastError, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task DispatchAsync_UsesClaimedTenantAndStoreForConfigurationAndData()
        {
            var outbox = CreateOutbox();
            var configuration = new FakeStoreConfigurationProvider("{\"StoreManagerEmail\":\"manager@example.test\"}");
            var data = new FakeInspectionDataReader();
            var dispatcher = new InspectionNotificationDispatcher(outbox, configuration, data, new FakeEmailSender());

            await dispatcher.DispatchAsync("tenant-a", "store-1", 7);

            Assert.Equal("tenant-a", configuration.Tenant);
            Assert.Equal("store-1", configuration.Store);
            Assert.Equal("tenant-a", data.Tenant);
            Assert.Equal("store-1", data.Store);
        }

        [Fact]
        public async Task DispatchAsync_ClaimFailure_DoesNotSendEmail()
        {
            var outbox = CreateOutbox();
            outbox.ClaimResult = null;
            var sender = new FakeEmailSender();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), sender);

            var result = await dispatcher.DispatchAsync("tenant-a", "store-1", 7);

            Assert.False(result);
            Assert.Empty(sender.Recipients);
            Assert.Equal(1, outbox.InspectionClaimCalls);
            Assert.Equal(0, outbox.GenericClaimCalls);
        }

        [Fact]
        public async Task DispatchAsync_Success_UsesInspectionStatusWithCurrentToken()
        {
            var outbox = CreateOutbox();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), new FakeEmailSender());

            Assert.True(await dispatcher.DispatchAsync("tenant-a", "store-1", 7));
            Assert.Equal("claim-7", outbox.LastStatusToken);
            Assert.Equal(1, outbox.InspectionSentCalls);
            Assert.Equal(0, outbox.GenericSentCalls);
        }

        [Fact]
        public async Task DispatchAsync_SmtpFailure_UsesInspectionFailureWithCurrentToken()
        {
            var outbox = CreateOutbox();
            var sender = new FakeEmailSender { Exception = new SmtpException("smtp failure") };
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), sender);

            Assert.False(await dispatcher.DispatchAsync("tenant-a", "store-1", 7));
            Assert.Equal("claim-7", outbox.LastStatusToken);
            Assert.Equal(1, outbox.InspectionFailedCalls);
            Assert.Equal(0, outbox.GenericFailedCalls);
        }

        [Fact]
        public async Task DispatchAsync_StatusUpdateFailure_ReturnsFalseWithoutMaskingProcessingFailure()
        {
            var outbox = CreateOutbox();
            outbox.StatusException = new InvalidOperationException("status update failed");
            var sender = new FakeEmailSender { Exception = new SmtpException("smtp failure") };
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), sender);

            var result = await dispatcher.DispatchAsync("tenant-a", "store-1", 7);

            Assert.False(result);
            Assert.Equal("claim-7", outbox.LastStatusToken);
        }

        [Fact]
        public async Task DispatchAsync_ZeroRecipients_MarksConfigurationFailure()
        {
            var outbox = CreateOutbox();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{}"), new FakeEmailSender());

            Assert.False(await dispatcher.DispatchAsync("tenant-a", "store-1", 7));
            Assert.Equal("No valid inspection notification recipients are configured.", outbox.LastError);
        }

        [Fact]
        public async Task DispatchAsync_PermanentRecipientFailure_MarksParentTerminalFailed()
        {
            var outbox = CreateOutbox();
            outbox.RecipientMaxAttempts = 1;
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), new FakeEmailSender { Exception = new SmtpException("failure") });

            Assert.False(await dispatcher.DispatchAsync("tenant-a", "store-1", 7));
            Assert.True(outbox.TerminalFailureCalls > 0);
            Assert.Equal("Failed", outbox.LastStatus);
        }

        [Fact]
        public async Task DispatchAsync_RejectsUnsafeInspectionLease()
        {
            var dispatcher = CreateDispatcher(CreateOutbox(), new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), new FakeEmailSender());

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => dispatcher.DispatchAsync("tenant-a", "store-1", 7, 59));
        }

        [Fact]
        public async Task DispatchAsync_ParentOwnershipLossBeforeRecipientSend_DoesNotUpdateStatus()
        {
            var outbox = CreateOutbox();
            outbox.ParentOwnershipLost = true;
            var sender = new FakeEmailSender();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), sender);

            Assert.False(await dispatcher.DispatchAsync("tenant-a", "store-1", 7));
            Assert.Empty(sender.Recipients);
            Assert.Equal(0, outbox.InspectionFailedCalls);
            Assert.Equal(0, outbox.InspectionSentCalls);
        }

        [Fact]
        public async Task DispatchAsync_ParentOwnershipLossDuringSend_CancelsSenderWithoutStatusUpdate()
        {
            var outbox = CreateOutbox();
            outbox.ParentOwnershipLostAfterInitialRenewal = true;
            var sender = new CancellableFakeEmailSender();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), sender, _ => TimeSpan.FromMilliseconds(1));

            var dispatch = dispatcher.DispatchAsync("tenant-a", "store-1", 7, 60);
            await sender.Started;
            Assert.False(await dispatch);
            Assert.True(sender.CancellationObserved);
            Assert.Equal(0, outbox.InspectionSentCalls);
            Assert.Equal(0, outbox.InspectionFailedCalls);
            Assert.Equal(0, outbox.RecipientFailedCalls);
        }

        [Fact]
        public async Task DispatchAsync_RecipientOwnershipLossDuringSend_CancelsSenderWithoutStatusUpdate()
        {
            var outbox = CreateOutbox();
            outbox.RecipientOwnershipLostAfterInitialClaim = true;
            var sender = new CancellableFakeEmailSender();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), sender, _ => TimeSpan.FromMilliseconds(1));

            var dispatch = dispatcher.DispatchAsync("tenant-a", "store-1", 7, 60);
            await sender.Started;
            Assert.False(await dispatch);
            Assert.True(sender.CancellationObserved);
            Assert.Equal(0, outbox.InspectionSentCalls);
            Assert.Equal(0, outbox.InspectionFailedCalls);
            Assert.Equal(0, outbox.RecipientFailedCalls);
        }

        [Fact]
        public async Task DispatchAsync_ParentRenewalFailureDuringSend_CancelsSenderAndObservesRenewalTask()
        {
            var outbox = CreateOutbox();
            outbox.ParentRenewalExceptionAfterInitialRenewal = new InvalidOperationException("parent renewal failed");
            var sender = new CancellableFakeEmailSender();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), sender, _ => TimeSpan.FromMilliseconds(1));

            var dispatch = dispatcher.DispatchAsync("tenant-a", "store-1", 7, 60);
            await sender.Started;
            Assert.False(await dispatch);
            Assert.True(sender.CancellationObserved);
            Assert.Equal(0, outbox.InspectionSentCalls);
            Assert.Equal(0, outbox.InspectionFailedCalls);
            Assert.Equal(0, outbox.RecipientFailedCalls);
        }

        [Fact]
        public async Task DispatchAsync_RecipientRenewalFailureDuringSend_CancelsSenderAndObservesRenewalTask()
        {
            var outbox = CreateOutbox();
            outbox.RecipientRenewalExceptionAfterInitialClaim = new InvalidOperationException("recipient renewal failed");
            var sender = new CancellableFakeEmailSender();
            var dispatcher = CreateDispatcher(outbox, new FakeStoreConfigurationProvider("{\"StoreAdminEmail\":\"admin@example.test\"}"), sender, _ => TimeSpan.FromMilliseconds(1));

            var dispatch = dispatcher.DispatchAsync("tenant-a", "store-1", 7, 60);
            await sender.Started;
            Assert.False(await dispatch);
            Assert.True(sender.CancellationObserved);
            Assert.Equal(0, outbox.InspectionSentCalls);
            Assert.Equal(0, outbox.InspectionFailedCalls);
            Assert.Equal(0, outbox.RecipientFailedCalls);
        }

        private static InspectionNotificationDispatcher CreateDispatcher(FakeOutbox outbox, FakeStoreConfigurationProvider configuration, IMasterEmailSender sender, Func<int, TimeSpan> renewalIntervalFactory = null)
            => new InspectionNotificationDispatcher(outbox, configuration, new FakeInspectionDataReader(), sender, renewalIntervalFactory: renewalIntervalFactory);

        private static FakeOutbox CreateOutbox()
            => new FakeOutbox(new NotificationOutboxDto
            {
                Id = 7,
                TenantName = "tenant-a",
                StoreCode = "store-1",
                OrderNo = "ORD-7",
                NotificationType = "Inspection",
                ClaimToken = "claim-7"
            });

        private sealed class FakeOutbox : INotificationOutboxService
        {
            private readonly NotificationOutboxDto _notification;
            public NotificationOutboxDto ClaimResult { get; set; }
            public string LastStatus { get; private set; }
            public string LastError { get; private set; }
            public string LastStatusToken { get; private set; }
            public int InspectionClaimCalls { get; private set; }
            public int InspectionSentCalls { get; private set; }
            public int InspectionFailedCalls { get; private set; }
            public int GenericClaimCalls { get; private set; }
            public int GenericSentCalls { get; private set; }
            public int GenericFailedCalls { get; private set; }
            public Exception StatusException { get; set; }
            public NotificationOutboxDto ParentRenewalResult { get; set; }
            public bool ParentOwnershipLost { get; set; }
            public int RecipientMaxAttempts { get; set; } = 3;
            public int TerminalFailureCalls { get; private set; }
            public int RecipientFailedCalls { get; private set; }
            public bool ParentOwnershipLostAfterInitialRenewal { get; set; }
            public bool RecipientOwnershipLostAfterInitialClaim { get; set; }
            public Exception ParentRenewalExceptionAfterInitialRenewal { get; set; }
            public Exception RecipientRenewalExceptionAfterInitialClaim { get; set; }
            private int _parentRenewalCalls;
            private int _recipientRenewalCalls;
            private readonly List<NotificationOutboxRecipientDto> _recipients = new List<NotificationOutboxRecipientDto>();
            private long _nextRecipientId = 1;

            public FakeOutbox(NotificationOutboxDto notification)
            {
                _notification = notification;
                ClaimResult = notification;
            }
            public Task<NotificationOutboxDto> CreateOrGetAsync(string tenantName, string storeCode, NotificationOutboxCreateRequestDto request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<long>> FindPendingInspectionIdsAsync(string tenantName, string storeCode, int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<NotificationOutboxDto> ClaimInspectionAsync(string tenantName, string storeCode, long id, int leaseSeconds, CancellationToken cancellationToken = default)
            {
                InspectionClaimCalls++;
                return Task.FromResult(tenantName == _notification.TenantName && storeCode == _notification.StoreCode && id == _notification.Id ? ClaimResult : null);
            }
            public Task<NotificationOutboxDto> RenewInspectionClaimAsync(string tenantName, string storeCode, long id, string claimToken, int leaseSeconds, CancellationToken cancellationToken = default)
            {
                if (++_parentRenewalCalls > 1)
                {
                    if (ParentRenewalExceptionAfterInitialRenewal != null) throw ParentRenewalExceptionAfterInitialRenewal;
                    if (ParentOwnershipLostAfterInitialRenewal) return Task.FromResult<NotificationOutboxDto>(null);
                }
                return Task.FromResult(ParentOwnershipLost ? null : (ParentRenewalResult ?? _notification));
            }
            public Task<IReadOnlyList<NotificationOutboxRecipientDto>> InitializeInspectionRecipientsAsync(long notificationId, string tenantName, string storeCode, IReadOnlyList<NotificationOutboxRecipientDto> recipients, CancellationToken cancellationToken = default)
            {
                if (_recipients.Count == 0)
                {
                    _recipients.AddRange(recipients.Select(x => new NotificationOutboxRecipientDto
                    {
                        Id = _nextRecipientId++, NotificationOutboxId = notificationId, TenantName = tenantName, StoreCode = storeCode,
                        RecipientEmail = x.RecipientEmail, RecipientKey = x.RecipientKey, Status = "Pending", MaxAttempts = RecipientMaxAttempts
                    }));
                }
                return Task.FromResult<IReadOnlyList<NotificationOutboxRecipientDto>>(_recipients.ToList());
            }
            public Task<IReadOnlyList<NotificationOutboxRecipientDto>> GetInspectionRecipientsAsync(long notificationId, string tenantName, string storeCode, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<NotificationOutboxRecipientDto>>(_recipients.ToList());
            public Task<NotificationOutboxRecipientDto> ClaimInspectionRecipientAsync(long notificationId, string tenantName, string storeCode, long recipientId, int leaseSeconds, CancellationToken cancellationToken = default)
            {
                var recipient = _recipients.SingleOrDefault(x => x.Id == recipientId && x.Status != "Sent");
                if (recipient == null) return Task.FromResult<NotificationOutboxRecipientDto>(null);
                recipient.Status = "Processing"; recipient.AttemptCount++; recipient.ClaimToken = $"recipient-{recipient.Id}";
                return Task.FromResult(recipient);
            }
            public Task<NotificationOutboxRecipientDto> RenewInspectionRecipientClaimAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, int leaseSeconds, CancellationToken cancellationToken = default)
            {
                if (++_recipientRenewalCalls > 0)
                {
                    if (RecipientRenewalExceptionAfterInitialClaim != null) throw RecipientRenewalExceptionAfterInitialClaim;
                    if (RecipientOwnershipLostAfterInitialClaim) return Task.FromResult<NotificationOutboxRecipientDto>(null);
                }
                return Task.FromResult(_recipients.SingleOrDefault(x => x.Id == recipientId && x.ClaimToken == claimToken));
            }
            public Task<NotificationOutboxRecipientDto> MarkInspectionRecipientSentAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, CancellationToken cancellationToken = default)
            {
                var recipient = _recipients.SingleOrDefault(x => x.Id == recipientId && x.ClaimToken == claimToken);
                if (recipient != null) recipient.Status = "Sent";
                return Task.FromResult(recipient);
            }
            public Task<NotificationOutboxRecipientDto> MarkInspectionRecipientFailedAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, string lastError, CancellationToken cancellationToken = default)
            {
                RecipientFailedCalls++;
                var recipient = _recipients.SingleOrDefault(x => x.Id == recipientId && x.ClaimToken == claimToken);
                if (recipient != null)
                {
                    recipient.Status = recipient.AttemptCount >= recipient.MaxAttempts ? "Failed" : "Pending";
                    recipient.LastError = lastError;
                }

                return Task.FromResult(recipient);
            }
            public Task<NotificationOutboxDto> MarkInspectionSentAsync(string tenantName, string storeCode, long id, string claimToken, CancellationToken cancellationToken = default)
            {
                InspectionSentCalls++;
                LastStatusToken = claimToken;
                if (StatusException != null) throw StatusException;
                LastStatus = "Sent";
                return Task.FromResult(_notification);
            }
            public Task<NotificationOutboxDto> MarkInspectionTerminalFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, CancellationToken cancellationToken = default)
            {
                TerminalFailureCalls++;
                LastStatus = "Failed";
                LastError = lastError;
                LastStatusToken = claimToken;
                return Task.FromResult(_notification);
            }
            public Task<NotificationOutboxDto> MarkInspectionFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, CancellationToken cancellationToken = default)
            {
                InspectionFailedCalls++;
                LastStatusToken = claimToken;
                if (StatusException != null) throw StatusException;
                LastStatus = "Failed";
                LastError = lastError;
                return Task.FromResult(_notification);
            }
            public Task<NotificationOutboxDto> ClaimAsync(string tenantName, string storeCode, long id, int leaseSeconds, CancellationToken cancellationToken = default)
            {
                GenericClaimCalls++;
                throw new InvalidOperationException("Generic claim API must not be used.");
            }
            public Task<NotificationOutboxDto> MarkSentAsync(string tenantName, string storeCode, long id, string claimToken, CancellationToken cancellationToken = default)
            {
                GenericSentCalls++;
                LastStatus = "Sent";
                return Task.FromResult(_notification);
            }
            public Task<NotificationOutboxDto> MarkFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, CancellationToken cancellationToken = default)
            {
                GenericFailedCalls++;
                LastStatus = "Failed";
                LastError = lastError;
                return Task.FromResult(_notification);
            }
        }

        private sealed class CancellableFakeEmailSender : IMasterEmailSender
        {
            private readonly TaskCompletionSource<bool> _started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public Task Started => _started.Task;
            public bool CancellationObserved { get; private set; }

            public async Task SendAsync(string tenantName, string storeCode, string recipientEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
            {
                _started.SetResult(true);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    CancellationObserved = true;
                    throw;
                }
            }
        }

        private sealed class FakeStoreConfigurationProvider : IStoreConfigurationProvider
        {
            private readonly string _json;
            public string Tenant { get; private set; }
            public string Store { get; private set; }
            public FakeStoreConfigurationProvider(string json) => _json = json;
            public Task<string> GetConfigurationJsonAsync(string tenantName, string storeCode, CancellationToken cancellationToken = default)
            {
                Tenant = tenantName;
                Store = storeCode;
                return Task.FromResult(_json);
            }
        }

        private sealed class FakeInspectionDataReader : IInspectionNotificationDataReader
        {
            public string Tenant { get; private set; }
            public string Store { get; private set; }
            public Task<InspectionNotificationData> GetAsync(string tenantName, string storeCode, string orderNo, CancellationToken cancellationToken = default)
            {
                Tenant = tenantName;
                Store = storeCode;
                return Task.FromResult(new InspectionNotificationData
                {
                    OrderNo = orderNo,
                    CustomerReference = "CUST-7",
                    Garments = new[]
                    {
                        new InspectionGarmentData { PieceNo = 1, ItemName = "Shirt", ExistingDefects = "Loose button" }
                    }
                } as InspectionNotificationData);
            }
        }

        private sealed class FakeEmailSender : IMasterEmailSender
        {
            public List<string> Recipients { get; } = new List<string>();
            public string Body { get; private set; }
            public Exception Exception { get; set; }
            public Task SendAsync(string tenantName, string storeCode, string recipientEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
            {
                if (Exception != null) throw Exception;
                Recipients.Add(recipientEmail);
                Body = htmlBody;
                return Task.CompletedTask;
            }
        }
    }
}
