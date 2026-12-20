using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.BusinessSerive.Data;
using LMS.Master.DTO.AI;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LMS.Master.BusinessSerive.AI.Services
{
    public sealed class ScopedCustomerInsightsService : ICustomerInsightsService
    {
        private static readonly string[] NonOutstandingStatusesUpper =
        {
            "DELIVERED",
            "COMPLETED",
            "CANCELLED",
            "CANCELED",
            "DELETED"
        };

        private readonly MasterDbContext _masterDbContext;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public ScopedCustomerInsightsService(
            MasterDbContext masterDbContext,
            IHttpContextAccessor httpContextAccessor)
        {
            _masterDbContext = masterDbContext ?? throw new ArgumentNullException(nameof(masterDbContext));
            _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
        }

        public async Task<ScopedCustomerOutstandingBalancesResult> GetScopedOutstandingBalancesAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext?.User?.Identity?.IsAuthenticated != true)
            {
                return Fail("Authentication required.");
            }

            if (!TryResolveScopedTenantStore(httpContext, out var tenantName, out var storeCode, out var scopeError))
            {
                return Fail(scopeError ?? "Unable to resolve tenant/store scope.");
            }

            var customers = await _masterDbContext.LaundryOrders
                .AsNoTracking()
                .Where(x => x.TenantName == tenantName
                            && x.StoreCode == storeCode
                            && x.NetPayable > 0
                            && !NonOutstandingStatusesUpper.Contains((x.Status ?? string.Empty).Trim().ToUpper()))
                .GroupBy(x => new
                {
                    CustomerId = string.IsNullOrWhiteSpace(x.CustCode) ? string.Empty : x.CustCode.Trim(),
                    CustomerName = string.IsNullOrWhiteSpace(x.CustomerName) ? string.Empty : x.CustomerName.Trim()
                })
                .Select(group => new CustomerOutstandingBalanceItem
                {
                    CustomerId = group.Key.CustomerId,
                    CustomerName = group.Key.CustomerName,
                    OutstandingAmount = group.Sum(x => x.NetPayable),
                    OutstandingOrderCount = group.Count()
                })
                .Where(x => x.OutstandingAmount > 0)
                .OrderByDescending(x => x.OutstandingAmount)
                .ThenBy(x => x.CustomerName)
                .ThenBy(x => x.CustomerId)
                .ToListAsync(cancellationToken);

            return new ScopedCustomerOutstandingBalancesResult
            {
                Success = true,
                Message = string.Empty,
                TenantName = tenantName,
                StoreCode = storeCode,
                Customers = customers
            };
        }

        private static ScopedCustomerOutstandingBalancesResult Fail(string message)
        {
            return new ScopedCustomerOutstandingBalancesResult
            {
                Success = false,
                Message = string.IsNullOrWhiteSpace(message) ? "Customer insights lookup failed." : message,
                TenantName = string.Empty,
                StoreCode = string.Empty,
                Customers = new System.Collections.Generic.List<CustomerOutstandingBalanceItem>()
            };
        }

        private bool TryResolveScopedTenantStore(
            HttpContext httpContext,
            out string tenantName,
            out string storeCode,
            out string validationError)
        {
            tenantName = string.Empty;
            storeCode = string.Empty;
            validationError = string.Empty;

            var claimTenant = httpContext.User.FindFirst("tenantName")?.Value?.Trim();
            var claimStoreCodes = httpContext.User.FindFirst("storeCodes")?.Value;
            var allowedStores = (claimStoreCodes ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x?.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var headerTenant = httpContext.Request.Headers["X-TenantName"].ToString()?.Trim();
            var headerStore = httpContext.Request.Headers["X-StoreCode"].ToString()?.Trim();

            if (string.IsNullOrWhiteSpace(claimTenant) || allowedStores.Count == 0)
            {
                validationError = "Tenant/store scope claims are required for customer insights access.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(headerTenant) || string.IsNullOrWhiteSpace(headerStore))
            {
                validationError = "Tenant/store scope headers are required for customer insights access.";
                return false;
            }

            if (!string.Equals(claimTenant, headerTenant, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Tenant scope mismatch.";
                return false;
            }

            if (!allowedStores.Contains(headerStore, StringComparer.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized store access.";
                return false;
            }

            tenantName = claimTenant;
            storeCode = headerStore;
            return true;
        }
    }
}
