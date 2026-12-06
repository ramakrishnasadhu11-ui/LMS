using LMS.Master.BusinessSerive.Data;
using LMS.Master.BusinessSerive.Services;
using LMS.Master.DTO;
using LMS.Master.DTO.Entity;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class CustomerOrderHistoryIntegrationTests : IClassFixture<RazorpaySqlServerFixture>
    {
        private readonly RazorpaySqlServerFixture _fixture;

        public CustomerOrderHistoryIntegrationTests(RazorpaySqlServerFixture fixture)
        {
            _fixture = fixture;
        }

        [Theory]
        [InlineData(10)]
        [InlineData(20)]
        [InlineData(50)]
        public async Task GetCustomerOrderHistory_UsesRequestedPageSizeAndStableOrdering(int pageSize)
        {
            EnsureFixtureReady();
            var tenant = Scope("pages");
            var store = "store-1";
            const string customer = "CUST-PAGES";

            await using var context = _fixture.CreateDbContext();
            var created = DateTime.UtcNow.AddMinutes(-60);
            var orderNumbers = Enumerable.Range(0, 55)
                .Select(_ => Guid.NewGuid().ToString("N"))
                .ToList();
            for (var index = 0; index < 55; index++)
            {
                context.LaundryOrders.Add(Order(tenant, store, customer, orderNumbers[index], "Received", created.AddMinutes(index), index + 1m, index % 2));
            }

            await context.SaveChangesAsync();
            var service = _fixture.CreateService(context, tenant, store);

            var first = await service.GetCustomerOrderHistory(tenant, store, customer, 1, pageSize);
            var second = await service.GetCustomerOrderHistory(tenant, store, customer, 2, pageSize);

            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            var firstResponse = Assert.IsType<CustomerOrderHistoryResponseDto>(first.ResultSet);
            var secondResponse = Assert.IsType<CustomerOrderHistoryResponseDto>(second.ResultSet);
            Assert.Equal(pageSize, firstResponse.Orders.Count);
            Assert.Equal(Math.Min(pageSize, 55 - pageSize), secondResponse.Orders.Count);
            Assert.Equal(55, firstResponse.TotalCount);
            Assert.Equal((int)Math.Ceiling(55d / pageSize), firstResponse.TotalPages);
            Assert.Equal(orderNumbers[54], firstResponse.Orders[0].OrderNo);
            Assert.Equal(orderNumbers[54 - pageSize], secondResponse.Orders[0].OrderNo);
        }

        [Fact]
        public async Task GetCustomerOrderHistory_NormalizesInvalidPagingValues()
        {
            EnsureFixtureReady();
            var tenant = Scope("invalid-pages");
            var store = "store-1";
            const string customer = "CUST-INVALID";

            await using var context = _fixture.CreateDbContext();
            context.LaundryOrders.AddRange(
                Order(tenant, store, customer, "ORD-1", "Received", DateTime.UtcNow.AddMinutes(-2), 10m, 0),
                Order(tenant, store, customer, "ORD-2", "Received", DateTime.UtcNow.AddMinutes(-1), 20m, 0));
            await context.SaveChangesAsync();

            var service = _fixture.CreateService(context, tenant, store);
            var invalidSize = await service.GetCustomerOrderHistory(tenant, store, customer, 1, 5);
            var negativeSize = await service.GetCustomerOrderHistory(tenant, store, customer, -3, -1);

            var invalidSizeResponse = Assert.IsType<CustomerOrderHistoryResponseDto>(invalidSize.ResultSet);
            var negativeSizeResponse = Assert.IsType<CustomerOrderHistoryResponseDto>(negativeSize.ResultSet);
            Assert.Equal(10, invalidSizeResponse.PageSize);
            Assert.Equal(1, invalidSizeResponse.Page);
            Assert.Equal(10, negativeSizeResponse.PageSize);
            Assert.Equal(1, negativeSizeResponse.Page);
        }

        [Fact]
        public async Task GetCustomerOrderHistory_AppliesIsolationSearchDateAndStatusCounts()
        {
            EnsureFixtureReady();
            var tenant = Scope("filters");
            var store = "store-1";
            const string customer = "CUST-FILTER";
            var utcStart = new DateTime(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);

            await using var context = _fixture.CreateDbContext();
            context.LaundryOrders.AddRange(
                Order(tenant, store, customer, "ORDER-ALPHA", "Processing", utcStart.AddHours(1), 100m, 20m, "INV-100"),
                Order(tenant, store, customer, "ORDER-BETA", "In Process", utcStart.AddHours(23), 200m, 50m, "INV-200"),
                Order(tenant, store, customer, "ORDER-GAMMA", "Delivered", utcStart.AddDays(1).AddHours(1), 300m, 0m, "INV-300"),
                Order(tenant, store, "OTHER-CUSTOMER", "ORDER-OTHER", "Received", utcStart.AddHours(2), 999m, 0m, "INV-999"),
                Order(tenant, "other-store", customer, "ORDER-STORE-OTHER", "Received", utcStart.AddHours(2), 999m, 0m, "INV-998"));
            await context.SaveChangesAsync();

            var service = _fixture.CreateService(context, tenant, store);
            var result = await service.GetCustomerOrderHistory(
                tenant,
                store,
                customer,
                page: 1,
                pageSize: 10,
                status: "processing",
                searchText: "INV-",
                fromDate: new DateOnly(2026, 1, 10),
                toDate: new DateOnly(2026, 1, 10),
                timeZoneIana: "UTC");

            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
            var response = Assert.IsType<CustomerOrderHistoryResponseDto>(result.ResultSet);
            Assert.Equal(2, response.Orders.Count);
            Assert.Contains(response.Orders, order => order.OrderNo == "ORDER-BETA");
            Assert.All(response.Orders, order => Assert.Equal("Processing", order.Status));
            Assert.Equal(2, response.Summary.TotalOrders);
            Assert.Equal(300m, response.Summary.TotalSpent);
            Assert.Equal(70m, response.Summary.PendingBalance);
            Assert.Equal(0, response.Summary.DeliveredOrders);
            Assert.Equal(2, response.StatusCounts.Single(x => x.Status == "Processing").Count);
            Assert.DoesNotContain(response.StatusCounts, x => x.Status == "Delivered");

            var invoiceSearch = await service.GetCustomerOrderHistory(
                tenant,
                store,
                customer,
                searchText: "INV-200",
                timeZoneIana: "UTC");
            var invoiceResponse = Assert.IsType<CustomerOrderHistoryResponseDto>(invoiceSearch.ResultSet);
            Assert.Equal("ORDER-BETA", Assert.Single(invoiceResponse.Orders).OrderNo);
        }

        [Fact]
        public async Task GetCustomerOrderHistory_UsesTenantLocalDateBoundariesAndAllScopeSummary()
        {
            EnsureFixtureReady();
            var tenant = Scope("timezone");
            var store = "store-1";
            const string customer = "CUST-TIMEZONE";

            await using var context = _fixture.CreateDbContext();
            context.LaundryOrders.AddRange(
                Order(tenant, store, customer, "ORD-BEFORE", "Received", new DateTime(2026, 1, 9, 18, 29, 59, DateTimeKind.Utc), 10m, 0),
                Order(tenant, store, customer, "ORD-IN", "Delivered", new DateTime(2026, 1, 9, 18, 30, 0, DateTimeKind.Utc), 20m, 0),
                Order(tenant, store, customer, "ORD-END", "Processing", new DateTime(2026, 1, 10, 18, 29, 59, DateTimeKind.Utc), 30m, 5m));
            await context.SaveChangesAsync();

            var service = _fixture.CreateService(context, tenant, store);
            var result = await service.GetCustomerOrderHistory(
                tenant,
                store,
                customer,
                status: "delivered",
                fromDate: new DateOnly(2026, 1, 10),
                toDate: new DateOnly(2026, 1, 10),
                timeZoneIana: "Asia/Kolkata");

            var response = Assert.IsType<CustomerOrderHistoryResponseDto>(result.ResultSet);
            Assert.Single(response.Orders);
            Assert.Equal("ORD-IN", response.Orders[0].OrderNo);
            Assert.Equal(2, response.Summary.TotalOrders);
            Assert.Equal(50m, response.Summary.TotalSpent);
            Assert.Equal(5m, response.Summary.PendingBalance);
            Assert.Equal(1, response.Summary.DeliveredOrders);
            Assert.Equal(1, response.TotalCount);
        }

        [Fact]
        public async Task GetCustomerOrderHistory_UsesDefaultPageAndPageSize()
        {
            EnsureFixtureReady();
            var tenant = Scope("default-pages");
            var store = "store-1";
            const string customer = "CUST-DEFAULT-PAGES";

            await using var context = _fixture.CreateDbContext();
            context.LaundryOrders.Add(Order(tenant, store, customer, "ORD-DEFAULT", "Received", DateTime.UtcNow, 10m, 0));
            await context.SaveChangesAsync();

            var service = _fixture.CreateService(context, tenant, store);
            var result = await service.GetCustomerOrderHistory(tenant, store, customer);
            var response = Assert.IsType<CustomerOrderHistoryResponseDto>(result.ResultSet);

            Assert.Equal(1, response.Page);
            Assert.Equal(10, response.PageSize);
        }

        [Fact]
        public async Task GetCustomerOrderHistory_HydratesOnlyCurrentPageAndPreservesRepeatedGarments()
        {
            EnsureFixtureReady();
            var tenant = Scope("hydration");
            var store = "store-1";
            const string customer = "CUST-HYDRATION";

            await using var context = _fixture.CreateDbContext();
            var first = Order(tenant, store, customer, "ORD-OLD", "Received", DateTime.UtcNow.AddDays(-2), 10m, 0);
            var second = Order(tenant, store, customer, "ORD-NEW", "Ready for Delivery", DateTime.UtcNow.AddDays(-1), 20m, 0);
            context.LaundryOrders.AddRange(first, second);
            await context.SaveChangesAsync();

            context.LaundryOrderItems.AddRange(
                Item(tenant, store, "ORD-OLD", "Sofa Cover", 1),
                Item(tenant, store, "ORD-OLD", "Sofa Cover", 2),
                Item(tenant, store, "ORD-NEW", "Sofa Cover", 1),
                Item(tenant, store, "ORD-NEW", "Shirt", 2));
            context.LaundryOrderTopUps.Add(new LaundryOrderTopUpEntity
            {
                LaundryOrderId = second.Id,
                TenantName = tenant,
                StoreCode = store,
                OrderNo = "ORD-NEW",
                LineNo = 1,
                TopUpName = "Premium Finish",
                ItemName = "Shirt",
                AppliedQuantity = 1,
                UnitPriceSnapshot = 5m,
                LineAmountSnapshot = 5m,
                ChargeType = "PerOrder",
                CreatedDate = DateTime.UtcNow
            });
            await context.SaveChangesAsync();

            var service = _fixture.CreateService(context, tenant, store);
            var result = await service.GetCustomerOrderHistory(tenant, store, customer, 1, 10);
            var response = Assert.IsType<CustomerOrderHistoryResponseDto>(result.ResultSet);
            var order = Assert.Single(response.Orders.Where(x => x.OrderNo == "ORD-NEW"));

            Assert.Equal("ORD-NEW", order.OrderNo);
            Assert.Equal(2, order.Items.Count);
            Assert.Equal(1, order.TopUps.Count);
            Assert.Equal(1, order.Items.Count(x => x.ItemName == "Sofa Cover"));
            Assert.Equal(1, order.Items.Count(x => x.ItemName == "Shirt"));
            Assert.DoesNotContain(order.Items, x => x.ItemName == "Sofa Cover" && x.PieceNo == 2);
        }

        [Fact]
        public async Task GetCustomerOrderHistory_ExecutesPagingInSql()
        {
            EnsureFixtureReady();
            var tenant = Scope("sql-paging");
            var store = "store-1";
            const string customer = "CUST-SQL-PAGING";
            var interceptor = new CustomerOrderHistoryCommandInterceptor();

            await using var context = _fixture.CreateDbContext(interceptor);
            context.LaundryOrders.AddRange(
                Order(tenant, store, customer, $"ORD-{Guid.NewGuid():N}".Substring(0, 20), "Received", DateTime.UtcNow.AddMinutes(-2), 10m, 0),
                Order(tenant, store, customer, $"ORD-{Guid.NewGuid():N}".Substring(0, 20), "Received", DateTime.UtcNow.AddMinutes(-1), 20m, 0));
            await context.SaveChangesAsync();

            var service = _fixture.CreateService(context, tenant, store);
            await service.GetCustomerOrderHistory(tenant, store, customer, 2, 10);

            Assert.Contains(interceptor.Commands, command => command.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)
                && command.Contains("FETCH", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public async Task GetCustomerOrderHistory_UsesDatabasePaginationAndDoesNotChangeGetLaundryOrdersContract()
        {
            EnsureFixtureReady();
            var tenant = Scope("sql");
            var store = "store-1";
            const string customer = "CUST-SQL";
            var olderOrderNo = $"ORD-{Guid.NewGuid():N}".Substring(0, 20);
            var newerOrderNo = $"ORD-{Guid.NewGuid():N}".Substring(0, 20);
            await using var context = _fixture.CreateDbContext();
            context.LaundryOrders.AddRange(
                Order(tenant, store, customer, olderOrderNo, "Received", DateTime.UtcNow.AddMinutes(-2), 10m, 0),
                Order(tenant, store, customer, newerOrderNo, "Received", DateTime.UtcNow.AddMinutes(-1), 20m, 0));
            await context.SaveChangesAsync();

            var service = _fixture.CreateService(context, tenant, store);
            var paged = await service.GetCustomerOrderHistory(tenant, store, customer, 1, 10);
            var legacy = await service.GetLaundryOrders(tenant, store, customer);

            var pagedResponse = Assert.IsType<CustomerOrderHistoryResponseDto>(paged.ResultSet);
            var legacyResponse = Assert.IsType<LaundryOrderResponseDto>(legacy.ResultSet);
            Assert.Equal(2, pagedResponse.Orders.Count);
            Assert.Equal(2, legacyResponse.Orders.Count);
            Assert.Equal(newerOrderNo, pagedResponse.Orders[0].OrderNo);
            Assert.Equal("CUST-SQL", legacyResponse.CustCode);
        }

        private void EnsureFixtureReady()
        {
            Assert.True(_fixture.IsAvailable, _fixture.UnavailableReason ?? "SQL Server LocalDB unavailable for integration tests.");
        }

        private static string Scope(string name) => $"history-{name}-{Guid.NewGuid():N}";

        private static LaundryOrderEntity Order(
            string tenant,
            string store,
            string customer,
            string orderNo,
            string status,
            DateTime createdDate,
            decimal totalAmount,
            decimal pendingAmount,
            string invoiceNo = null)
        {
            return new LaundryOrderEntity
            {
                TenantName = tenant,
                StoreCode = store,
                CustCode = customer,
                CustomerName = customer,
                OrderNo = orderNo,
                InvoiceNo = invoiceNo ?? orderNo.Replace("ORD", "INV"),
                ServiceType = "Dry Clean",
                OrderMode = "pieces",
                Status = status,
                CreatedDate = createdDate,
                TotalAmount = totalAmount,
                PendingAmount = pendingAmount,
                NetPayable = pendingAmount,
                PaymentMode = "Cash"
            };
        }

        private static LaundryOrderItemEntity Item(string tenant, string store, string orderNo, string itemName, int pieceNo)
        {
            return new LaundryOrderItemEntity
            {
                TenantName = tenant,
                StoreCode = store,
                OrderNo = orderNo,
                ServiceType = "Dry Clean",
                Category = "Household",
                ItemName = itemName,
                PieceNo = pieceNo,
                UnitPrice = 10m,
                CreatedDate = DateTime.UtcNow
            };
        }
    }

    internal sealed class CustomerOrderHistoryCommandInterceptor : DbCommandInterceptor
    {
        public List<string> Commands { get; } = new List<string>();

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
