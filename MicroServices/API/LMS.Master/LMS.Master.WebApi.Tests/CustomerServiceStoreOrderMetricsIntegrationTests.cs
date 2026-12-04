using LMS.Master.BusinessSerive.Data;
using LMS.Master.BusinessSerive.Services;
using LMS.Master.DTO;
using LMS.Master.DTO.Entity;
using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class CustomerServiceStoreOrderMetricsIntegrationTests : IClassFixture<RazorpaySqlServerFixture>
    {
        private readonly RazorpaySqlServerFixture _fixture;

        public CustomerServiceStoreOrderMetricsIntegrationTests(RazorpaySqlServerFixture fixture)
        {
            _fixture = fixture;
        }

        [Fact]
        public async Task GetStoreOrderMetrics_UsesStoreScopeStatusAliasesDateBoundariesAndPaymentTotals()
        {
            Assert.True(_fixture.IsAvailable, _fixture.UnavailableReason ?? "SQL Server LocalDB unavailable for integration tests.");

            var tenant = $"metrics-{Guid.NewGuid():N}";
            var store = $"store-{Guid.NewGuid():N}";
            var otherStore = $"other-{Guid.NewGuid():N}";
            var todayStart = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            var tomorrowStart = todayStart.AddDays(1);

            await using var context = _fixture.CreateDbContext();
            context.LaundryOrders.AddRange(
                Order(tenant, store, "REC", "Received", todayStart, 10m, 5m, 3m, "Cash"),
                Order(tenant, store, "PROC", "Processing", todayStart.AddHours(1), 20m, 0m, 0m, "Cash"),
                Order(tenant, store, "INPROC", "In Process", todayStart.AddHours(2), 30m, 0m, 0m, "Cash"),
                Order(tenant, store, "READY", "Ready", todayStart.AddHours(3), 40m, 0m, 0m, "Cash"),
                Order(tenant, store, "READYFD", "Ready for Delivery", todayStart.AddHours(4), 50m, 7m, 4m, "UPI"),
                Order(tenant, store, "DELIVERED", "Delivered", todayStart.AddHours(5), 0m, 0m, 0m, "Cash"),
                Order(tenant, store, "CANCELLED", "Cancelled", todayStart.AddHours(6), 99m, 0m, 0m, "Cash"),
                Order(tenant, store, "CANCELED", "Canceled", todayStart.AddHours(6), 99m, 0m, 0m, "Cash"),
                Order(tenant, store, "DELETED", "Deleted", todayStart.AddHours(6), 99m, 0m, 0m, "Cash"),
                Order(tenant, store, "COMPLETED", "Completed", todayStart.AddHours(6), 99m, 0m, 0m, "Cash"),
                Order(tenant, store, "BEFORE", "Received", todayStart.AddTicks(-1), 100m, 0m, 0m, "Cash"),
                Order(tenant, store, "BOUNDARY", "Received", tomorrowStart, 100m, 0m, 0m, "Cash"),
                Order(tenant, otherStore, "OTHER", "Received", todayStart, 100m, 0m, 0m, "Cash"));
            await context.SaveChangesAsync();

            var service = _fixture.CreateService(context, tenant, store);
            var result = await service.GetStoreOrderMetrics(tenant, store, todayStart, tomorrowStart);

            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            var metrics = Assert.IsType<StoreOrderMetricsDto>(result.ResultSet);
            Assert.Equal(8, metrics.TotalOrders);
            Assert.Equal(3, metrics.ReceivedOrders);
            Assert.Equal(2, metrics.ProcessingOrders);
            Assert.Equal(2, metrics.ReadyOrders);
            Assert.Equal(1, metrics.DeliveredOrders);
            Assert.Equal(7, metrics.PendingPaymentCount);
            Assert.Equal(350m, metrics.PendingPaymentAmount);
            Assert.Equal(6, metrics.TodaysOrders);
            Assert.Equal(12m, metrics.AdvanceUsedToday);
            Assert.Equal(7m, metrics.AmountCollectedToday);
            Assert.Equal(3m, metrics.CashCollectedToday);
            Assert.Equal(4m, metrics.UpiCollectedToday);
            Assert.Equal(0m, metrics.CardCollectedToday);
        }

        private static LaundryOrderEntity Order(
            string tenant,
            string store,
            string orderNo,
            string status,
            DateTime createdDate,
            decimal netPayable,
            decimal advanceUsed,
            decimal paidNow,
            string paymentMode)
        {
            return new LaundryOrderEntity
            {
                TenantName = tenant,
                StoreCode = store,
                CustCode = "CUST-METRICS",
                CustomerName = "Metrics Customer",
                OrderNo = orderNo,
                ServiceType = "Laundry",
                OrderMode = "pieces",
                Status = status,
                CreatedDate = createdDate,
                TotalAmount = netPayable + paidNow,
                NetPayable = netPayable,
                PendingAmount = netPayable,
                AdvanceUsed = advanceUsed,
                PaidNow = paidNow,
                PaymentMode = paymentMode
            };
        }
    }
}
