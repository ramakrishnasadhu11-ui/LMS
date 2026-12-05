using LMS.Master.WebApi.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class InspectionNotificationWorkerTests
    {
        [Fact]
        public async Task Worker_UsesEachDiscoveredNotificationScope()
        {
            var outbox = new FakeOutbox
            {
                Notifications = new[]
                {
                    new LMS.Master.DTO.NotificationOutboxDto { Id = 1, TenantName = "tenant-a", StoreCode = "store-1", OrderNo = "order-a" },
                    new LMS.Master.DTO.NotificationOutboxDto { Id = 2, TenantName = "tenant-b", StoreCode = "store-2", OrderNo = "order-b" }
                }
            };
            var dispatcher = new FakeDispatcher();
            var scopeFactory = new TestScopeFactory(outbox, dispatcher);
            var logger = new TestLogger<InspectionNotificationWorker>();
            var worker = new InspectionNotificationWorker(scopeFactory, logger);
            using var cancellation = new CancellationTokenSource(100);

            await worker.StartAsync(cancellation.Token);
            await worker.StopAsync(CancellationToken.None);

            Assert.Equal(new[] { "tenant-a/store-1/1", "tenant-b/store-2/2" }, dispatcher.Scopes);
            Assert.Contains(logger.Messages, x => x == "Inspection notification worker started.");
            Assert.Contains(logger.Messages, x => x == "Inspection notification worker polling cycle started.");
            Assert.Contains(logger.Messages, x => x == "Inspection notification worker discovered 2 eligible notifications.");
            Assert.Contains(logger.Messages, x => x == "Inspection notification dispatched successfully. OutboxId: 1, TenantName: tenant-a, StoreCode: store-1, OrderNo: order-a.");
            Assert.Contains(logger.Messages, x => x == "Inspection notification dispatched successfully. OutboxId: 2, TenantName: tenant-b, StoreCode: store-2, OrderNo: order-b.");
            Assert.Contains(logger.Messages, x => x == "Inspection notification worker stopped.");
        }

        private sealed class TestLogger<T> : ILogger<T>
        {
            public List<string> Messages { get; } = new List<string>();

            public IDisposable BeginScope<TState>(TState state) => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception exception,
                Func<TState, Exception, string> formatter)
            {
                Messages.Add(formatter(state, exception));
            }
        }

        private sealed class TestScopeFactory : IServiceScopeFactory
        {
            private readonly IServiceScope _scope;

            public TestScopeFactory(FakeOutbox outbox, FakeDispatcher dispatcher)
            {
                _scope = new TestScope(new TestServiceProvider(outbox, dispatcher));
            }

            public IServiceScope CreateScope() => _scope;
        }

        private sealed class TestScope : IServiceScope
        {
            public TestScope(IServiceProvider serviceProvider) => ServiceProvider = serviceProvider;
            public IServiceProvider ServiceProvider { get; }
            public void Dispose() { }
        }

        private sealed class TestServiceProvider : IServiceProvider
        {
            private readonly FakeOutbox _outbox;
            private readonly FakeDispatcher _dispatcher;
            public TestServiceProvider(FakeOutbox outbox, FakeDispatcher dispatcher) { _outbox = outbox; _dispatcher = dispatcher; }
            public object GetService(Type serviceType)
                => serviceType == typeof(LMS.Master.BusinessSerive.Interfaces.INotificationOutboxService) ? _outbox
                    : serviceType == typeof(LMS.Master.BusinessSerive.Interfaces.IInspectionNotificationDispatcher) ? _dispatcher
                    : null;
        }

        private sealed class FakeOutbox : LMS.Master.BusinessSerive.Interfaces.INotificationOutboxService
        {
            public IReadOnlyList<LMS.Master.DTO.NotificationOutboxDto> Notifications { get; set; } = new List<LMS.Master.DTO.NotificationOutboxDto>();
            public Task<IReadOnlyList<LMS.Master.DTO.NotificationOutboxDto>> FindPendingInspectionAsync(int batchSize, CancellationToken cancellationToken = default)
            {
                var result = Notifications;
                Notifications = Array.Empty<LMS.Master.DTO.NotificationOutboxDto>();
                return Task.FromResult(result);
            }
            public Task<LMS.Master.DTO.NotificationOutboxDto> CreateOrGetAsync(string t, string s, LMS.Master.DTO.NotificationOutboxCreateRequestDto r, CancellationToken c = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<long>> FindPendingInspectionIdsAsync(string t, string s, int b, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxDto> ClaimInspectionAsync(string t, string s, long i, int l, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxDto> RenewInspectionClaimAsync(string t, string s, long i, string ct, int l, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxDto> MarkInspectionSentAsync(string t, string s, long i, string ct, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxDto> MarkInspectionFailedAsync(string t, string s, long i, string ct, string e, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxDto> MarkInspectionTerminalFailedAsync(string t, string s, long i, string ct, string e, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxDto> ClaimAsync(string t, string s, long i, int l, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxDto> MarkSentAsync(string t, string s, long i, string ct, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxDto> MarkFailedAsync(string t, string s, long i, string ct, string e, CancellationToken c = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<LMS.Master.DTO.NotificationOutboxRecipientDto>> InitializeInspectionRecipientsAsync(long i, string t, string s, IReadOnlyList<LMS.Master.DTO.NotificationOutboxRecipientDto> r, CancellationToken c = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<LMS.Master.DTO.NotificationOutboxRecipientDto>> GetInspectionRecipientsAsync(long i, string t, string s, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxRecipientDto> ClaimInspectionRecipientAsync(long i, string t, string s, long r, int l, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxRecipientDto> RenewInspectionRecipientClaimAsync(long i, string t, string s, long r, string ct, int l, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxRecipientDto> MarkInspectionRecipientSentAsync(long i, string t, string s, long r, string ct, CancellationToken c = default) => throw new NotSupportedException();
            public Task<LMS.Master.DTO.NotificationOutboxRecipientDto> MarkInspectionRecipientFailedAsync(long i, string t, string s, long r, string ct, string e, CancellationToken c = default) => throw new NotSupportedException();
        }

        private sealed class FakeDispatcher : LMS.Master.BusinessSerive.Interfaces.IInspectionNotificationDispatcher
        {
            public List<string> Scopes { get; } = new List<string>();
            public Task<bool> DispatchAsync(string tenantName, string storeCode, long notificationId, int leaseSeconds = 300, CancellationToken cancellationToken = default)
            {
                Scopes.Add($"{tenantName}/{storeCode}/{notificationId}");
                return Task.FromResult(true);
            }
        }
    }
}
