using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Services;
using LMS.Master.BusinessSerive.Data;
using LMS.Master.DTO.Entity;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class ScopedCustomerInsightsServiceTests
    {
        [Fact]
        public async Task GetScopedOutstandingBalancesAsync_AggregatesMultipleOrders_ExcludesStatuses_AndSortsDescending()
        {
            var dbName = $"ScopedCustomerInsightsServiceTests_{Guid.NewGuid():N}";
            var options = new DbContextOptionsBuilder<MasterDbContext>()
                .UseSqlServer($"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;")
                .Options;

            await using var db = new MasterDbContext(options);
            await db.Database.EnsureCreatedAsync();

            db.LaundryOrders.AddRange(new[]
            {
                NewOrder("tenant@example.com", "S1", "C1", "Alice", "Received", 120m),
                NewOrder("tenant@example.com", "S1", "C1", "Alice", "Processing", 80m),
                NewOrder("tenant@example.com", "S1", "C2", "Bob", "In Process", 150m),
                NewOrder("tenant@example.com", "S1", "C2", "Bob", "Delivered", 99m),
                NewOrder("tenant@example.com", "S1", "C3", "Charlie", "Completed", 75m),
                NewOrder("tenant@example.com", "S1", "C4", "Delta", "Cancelled", 30m),
                NewOrder("tenant@example.com", "S1", "C5", "Echo", "Deleted", 45m),
                NewOrder("tenant@example.com", "S1", "C6", "Foxtrot", "Processing", 0m),
                NewOrder("tenant@example.com", "S1", "C7", "Golf", "Received", -5m),
                NewOrder("tenant@example.com", "S2", "C8", "Hotel", "Received", 500m),
                NewOrder("other@example.com", "S1", "C9", "India", "Received", 500m)
            });
            await db.SaveChangesAsync();

            var accessor = CreateAccessor("tenant@example.com", "S1", "S1,S2", authenticated: true);
            var service = new ScopedCustomerInsightsService(db, accessor.Object);

            var result = await service.GetScopedOutstandingBalancesAsync(CancellationToken.None);

            Assert.True(result.Success);
            Assert.Equal("tenant@example.com", result.TenantName);
            Assert.Equal("S1", result.StoreCode);

            Assert.Equal(2, result.Customers.Count);

            Assert.Equal("C1", result.Customers[0].CustomerId);
            Assert.Equal("Alice", result.Customers[0].CustomerName);
            Assert.Equal(200m, result.Customers[0].OutstandingAmount);
            Assert.Equal(2, result.Customers[0].OutstandingOrderCount);

            Assert.Equal("C2", result.Customers[1].CustomerId);
            Assert.Equal("Bob", result.Customers[1].CustomerName);
            Assert.Equal(150m, result.Customers[1].OutstandingAmount);
            Assert.Equal(1, result.Customers[1].OutstandingOrderCount);

            await db.Database.EnsureDeletedAsync();
        }

        [Fact]
        public async Task GetScopedOutstandingBalancesAsync_Unauthenticated_FailsClosed()
        {
            var dbName = $"ScopedCustomerInsightsServiceTests_{Guid.NewGuid():N}";
            var options = new DbContextOptionsBuilder<MasterDbContext>()
                .UseSqlServer($"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;")
                .Options;

            await using var db = new MasterDbContext(options);
            await db.Database.EnsureCreatedAsync();

            var accessor = CreateAccessor("tenant@example.com", "S1", "S1", authenticated: false);
            var service = new ScopedCustomerInsightsService(db, accessor.Object);

            var result = await service.GetScopedOutstandingBalancesAsync(CancellationToken.None);

            Assert.False(result.Success);
            Assert.Contains("Authentication required", result.Message);
            Assert.Empty(result.Customers);

            await db.Database.EnsureDeletedAsync();
        }

        [Fact]
        public async Task GetScopedOutstandingBalancesAsync_HeaderStoreNotAuthorized_FailsClosed()
        {
            var dbName = $"ScopedCustomerInsightsServiceTests_{Guid.NewGuid():N}";
            var options = new DbContextOptionsBuilder<MasterDbContext>()
                .UseSqlServer($"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;")
                .Options;

            await using var db = new MasterDbContext(options);
            await db.Database.EnsureCreatedAsync();

            var accessor = CreateAccessor("tenant@example.com", "S9", "S1,S2", authenticated: true);
            var service = new ScopedCustomerInsightsService(db, accessor.Object);

            var result = await service.GetScopedOutstandingBalancesAsync(CancellationToken.None);

            Assert.False(result.Success);
            Assert.Contains("Unauthorized store access", result.Message);
            Assert.Empty(result.Customers);

            await db.Database.EnsureDeletedAsync();
        }

        [Fact]
        public async Task GetScopedOutstandingBalancesAsync_StatusComparison_IsCaseInsensitive_ForExclusions()
        {
            var dbName = $"ScopedCustomerInsightsServiceTests_{Guid.NewGuid():N}";
            var options = new DbContextOptionsBuilder<MasterDbContext>()
                .UseSqlServer($"Server=(localdb)\\mssqllocaldb;Database={dbName};Trusted_Connection=True;")
                .Options;

            await using var db = new MasterDbContext(options);
            await db.Database.EnsureCreatedAsync();

            db.LaundryOrders.AddRange(new[]
            {
                NewOrder("tenant@example.com", "S1", "C1", "Alice", " canceled ", 50m),
                NewOrder("tenant@example.com", "S1", "C1", "Alice", "COMPLETED", 50m),
                NewOrder("tenant@example.com", "S1", "C2", "Bob", "received", 25m)
            });
            await db.SaveChangesAsync();

            var accessor = CreateAccessor("tenant@example.com", "S1", "S1", authenticated: true);
            var service = new ScopedCustomerInsightsService(db, accessor.Object);

            var result = await service.GetScopedOutstandingBalancesAsync(CancellationToken.None);

            Assert.True(result.Success);
            Assert.Single(result.Customers);
            Assert.Equal("C2", result.Customers[0].CustomerId);
            Assert.Equal(25m, result.Customers[0].OutstandingAmount);

            await db.Database.EnsureDeletedAsync();
        }

        private static LaundryOrderEntity NewOrder(
            string tenant,
            string store,
            string custCode,
            string customerName,
            string status,
            decimal netPayable)
        {
            return new LaundryOrderEntity
            {
                TenantName = tenant,
                StoreCode = store,
                CustCode = custCode,
                CustomerName = customerName,
                OrderNo = Guid.NewGuid().ToString("N"),
                ServiceType = "Wash",
                OrderMode = "Regular",
                Status = status,
                NetPayable = netPayable,
                PaymentMode = "Cash",
                CreatedDate = DateTime.UtcNow
            };
        }

        private static Mock<IHttpContextAccessor> CreateAccessor(string tenantName, string headerStoreCode, string allowedStoreCodes, bool authenticated)
        {
            var context = new DefaultHttpContext();
            context.Request.Headers["X-TenantName"] = tenantName;
            context.Request.Headers["X-StoreCode"] = headerStoreCode;

            var identity = authenticated
                ? new ClaimsIdentity(new List<Claim>
                {
                    new Claim("tenantName", tenantName),
                    new Claim("storeCodes", allowedStoreCodes)
                }, "Test")
                : new ClaimsIdentity();

            context.User = new ClaimsPrincipal(identity);

            var accessor = new Mock<IHttpContextAccessor>(MockBehavior.Strict);
            accessor.SetupGet(x => x.HttpContext).Returns(context);
            return accessor;
        }
    }
}
