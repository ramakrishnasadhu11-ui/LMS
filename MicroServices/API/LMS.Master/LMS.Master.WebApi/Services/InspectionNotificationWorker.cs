using LMS.Master.BusinessSerive.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.WebApi.Services
{
    public sealed class InspectionNotificationWorker : BackgroundService
    {
        private const int BatchSize = 100;
        private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(30);
        private readonly IConfiguration _configuration;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<InspectionNotificationWorker> _logger;

        public InspectionNotificationWorker(
            IConfiguration configuration,
            IServiceScopeFactory scopeFactory,
            ILogger<InspectionNotificationWorker> logger)
        {
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
            _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await ProcessConfiguredScopeAsync(stoppingToken);

                try
                {
                    await Task.Delay(PollingInterval, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        private async Task ProcessConfiguredScopeAsync(CancellationToken cancellationToken)
        {
            var tenantName = _configuration["InspectionWorker:TenantName"]?.Trim();
            var storeCode = _configuration["InspectionWorker:StoreCode"]?.Trim();
            if (string.IsNullOrWhiteSpace(tenantName) || string.IsNullOrWhiteSpace(storeCode))
            {
                _logger.LogError(
                    "Inspection notification worker is not configured. Both InspectionWorker:TenantName and InspectionWorker:StoreCode must be set; no notifications will be processed.");
                return;
            }

            try
            {
                using var scope = _scopeFactory.CreateScope();
                var outbox = scope.ServiceProvider.GetRequiredService<INotificationOutboxService>();
                var dispatcher = scope.ServiceProvider.GetRequiredService<IInspectionNotificationDispatcher>();
                var notificationIds = await outbox.FindPendingInspectionIdsAsync(tenantName, storeCode, BatchSize, cancellationToken);

                foreach (var notificationId in notificationIds)
                {
                    await dispatcher.DispatchAsync(tenantName, storeCode, notificationId, cancellationToken: cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Inspection notification worker failed while processing configured tenant {TenantName} and store {StoreCode}.", tenantName, storeCode);
            }
        }
    }
}
