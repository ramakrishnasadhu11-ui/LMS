using LMS.Master.BusinessSerive.Interfaces;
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
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<InspectionNotificationWorker> _logger;

        public InspectionNotificationWorker(
            IServiceScopeFactory scopeFactory,
            ILogger<InspectionNotificationWorker> logger)
        {
            _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Inspection notification worker started.");

            try
            {
                while (!stoppingToken.IsCancellationRequested)
                {
                    _logger.LogInformation("Inspection notification worker polling cycle started.");
                    await ProcessPendingNotificationsAsync(stoppingToken);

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
            finally
            {
                _logger.LogInformation("Inspection notification worker stopped.");
            }
        }

        private async Task ProcessPendingNotificationsAsync(CancellationToken cancellationToken)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var outbox = scope.ServiceProvider.GetRequiredService<INotificationOutboxService>();
                var dispatcher = scope.ServiceProvider.GetRequiredService<IInspectionNotificationDispatcher>();
                var notifications = await outbox.FindPendingInspectionAsync(BatchSize, cancellationToken);
                _logger.LogInformation(
                    "Inspection notification worker discovered {NotificationCount} eligible notifications.",
                    notifications.Count);

                foreach (var notification in notifications)
                {
                    try
                    {
                        var dispatched = await dispatcher.DispatchAsync(notification.TenantName, notification.StoreCode, notification.Id, cancellationToken: cancellationToken);
                        if (dispatched)
                        {
                            _logger.LogInformation(
                                "Inspection notification dispatched successfully. OutboxId: {OutboxId}, TenantName: {TenantName}, StoreCode: {StoreCode}, OrderNo: {OrderNo}.",
                                notification.Id,
                                notification.TenantName,
                                notification.StoreCode,
                                notification.OrderNo);
                        }
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError(
                            exception,
                            "Inspection notification dispatch failed. OutboxId: {OutboxId}, TenantName: {TenantName}, StoreCode: {StoreCode}, OrderNo: {OrderNo}.",
                            notification.Id,
                            notification.TenantName,
                            notification.StoreCode,
                            notification.OrderNo);
                        throw;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Inspection notification worker failed while processing pending notifications across tenant and store scopes.");
            }
        }
    }
}
