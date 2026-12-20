using System;
using System.Collections.Generic;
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
    public sealed class ScopedBusinessAnalyticsService : IBusinessAnalyticsService
    {
        private static readonly string[] NonPendingStatusesUpper =
        {
            "DELIVERED",
            "COMPLETED",
            "CANCELLED",
            "CANCELED",
            "DELETED"
        };

        private const string AnalyticsDisclaimer = "Collected amounts are sums of PaidNow for orders created during the selected period, not payments captured during that period.";

        private readonly MasterDbContext _masterDbContext;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public ScopedBusinessAnalyticsService(
            MasterDbContext masterDbContext,
            IHttpContextAccessor httpContextAccessor)
        {
            _masterDbContext = masterDbContext ?? throw new ArgumentNullException(nameof(masterDbContext));
            _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
        }

        public async Task<ScopedBusinessAnalyticsResult> GetScopedAnalyticsAsync(
            BusinessAnalyticsQuery query,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var request = query ?? new BusinessAnalyticsQuery();
            var fromCreatedDateUtc = request.FromCreatedDateUtc;
            var toCreatedDateUtc = request.ToCreatedDateUtc;

            if (!TryValidateDateRange(fromCreatedDateUtc, toCreatedDateUtc, out var dateValidationError))
            {
                return Fail(dateValidationError ?? "Invalid analytics date range.");
            }

            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext?.User?.Identity?.IsAuthenticated != true)
            {
                return Fail("Authentication required.");
            }

            if (!TryResolveScopedTenantStore(httpContext, out var tenantName, out var storeCode, out var scopeError))
            {
                return Fail(scopeError ?? "Unable to resolve tenant/store scope.");
            }

            var scopedOrders = _masterDbContext.LaundryOrders
                .AsNoTracking()
                .Where(x => x.TenantName == tenantName && x.StoreCode == storeCode);

            if (fromCreatedDateUtc.HasValue)
            {
                var start = DateTime.SpecifyKind(fromCreatedDateUtc.Value, DateTimeKind.Utc);
                scopedOrders = scopedOrders.Where(x => x.CreatedDate >= start);
            }

            if (toCreatedDateUtc.HasValue)
            {
                var end = DateTime.SpecifyKind(toCreatedDateUtc.Value, DateTimeKind.Utc);
                scopedOrders = scopedOrders.Where(x => x.CreatedDate < end);
            }

            var totalOrders = await scopedOrders.CountAsync(cancellationToken);

            var pendingOrders = await scopedOrders.CountAsync(
                x => !NonPendingStatusesUpper.Contains((x.Status ?? string.Empty).Trim().ToUpper()),
                cancellationToken);

            var ordersByStatus = await scopedOrders
                .GroupBy(x => string.IsNullOrWhiteSpace(x.Status) ? "Unknown" : x.Status.Trim())
                .Select(group => new BusinessAnalyticsOrderStatusCount
                {
                    Status = group.Key,
                    Count = group.Count()
                })
                .OrderBy(x => x.Status)
                .ToListAsync(cancellationToken);

            var amountCollected = await scopedOrders.SumAsync(x => (decimal?)x.PaidNow, cancellationToken) ?? 0m;
            var outstandingAmount = await scopedOrders.SumAsync(x => (decimal?)x.NetPayable, cancellationToken) ?? 0m;

            var scopedOrderNos = scopedOrders
                .Where(x => !string.IsNullOrWhiteSpace(x.OrderNo))
                .Select(x => x.OrderNo);

            var topServicesByPieceCount = await _masterDbContext.LaundryOrderItems
                .AsNoTracking()
                .Where(x => x.TenantName == tenantName
                            && x.StoreCode == storeCode
                            && !string.IsNullOrWhiteSpace(x.ServiceType)
                            && !string.IsNullOrWhiteSpace(x.OrderNo)
                            && scopedOrderNos.Contains(x.OrderNo))
                .GroupBy(x => x.ServiceType.Trim())
                .Select(group => new BusinessAnalyticsServicePieceCount
                {
                    ServiceType = group.Key,
                    PieceCount = group.Count()
                })
                .OrderByDescending(x => x.PieceCount)
                .ThenBy(x => x.ServiceType)
                .Take(5)
                .ToListAsync(cancellationToken);

            return new ScopedBusinessAnalyticsResult
            {
                Success = true,
                Message = string.Empty,
                TenantName = tenantName,
                StoreCode = storeCode,
                FromCreatedDateUtc = fromCreatedDateUtc,
                ToCreatedDateUtc = toCreatedDateUtc,
                Disclaimer = AnalyticsDisclaimer,
                Snapshot = new BusinessAnalyticsSnapshot
                {
                    TotalOrders = totalOrders,
                    PendingOrders = pendingOrders,
                    OrdersByStatus = ordersByStatus,
                    AmountCollected = amountCollected,
                    OutstandingAmount = outstandingAmount,
                    TopServicesByPieceCount = topServicesByPieceCount
                }
            };
        }

        private static bool TryValidateDateRange(
            DateTime? fromCreatedDateUtc,
            DateTime? toCreatedDateUtc,
            out string validationError)
        {
            if (!fromCreatedDateUtc.HasValue || !toCreatedDateUtc.HasValue)
            {
                validationError = string.Empty;
                return true;
            }

            if (toCreatedDateUtc.Value <= fromCreatedDateUtc.Value)
            {
                validationError = "Invalid analytics date range. ToCreatedDateUtc must be greater than FromCreatedDateUtc.";
                return false;
            }

            validationError = string.Empty;
            return true;
        }

        private static ScopedBusinessAnalyticsResult Fail(string message)
        {
            return new ScopedBusinessAnalyticsResult
            {
                Success = false,
                Message = string.IsNullOrWhiteSpace(message) ? "Analytics lookup failed." : message,
                TenantName = string.Empty,
                StoreCode = string.Empty,
                Disclaimer = AnalyticsDisclaimer,
                Snapshot = new BusinessAnalyticsSnapshot()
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
            var hasTenantClaim = !string.IsNullOrWhiteSpace(claimTenant);
            var hasStoreCodesClaim = !string.IsNullOrWhiteSpace(claimStoreCodes);

            var allowedStores = (claimStoreCodes ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x?.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var headerTenant = httpContext.Request.Headers["X-TenantName"].ToString()?.Trim();
            var headerStore = httpContext.Request.Headers["X-StoreCode"].ToString()?.Trim();
            var hasTenantHeader = !string.IsNullOrWhiteSpace(headerTenant);
            var hasStoreHeader = !string.IsNullOrWhiteSpace(headerStore);

            if (!hasTenantClaim)
            {
                validationError = "Tenant/store scope claims are required for pricing access.";
                return false;
            }

            if (!hasStoreCodesClaim || allowedStores.Count == 0)
            {
                validationError = "Tenant/store scope claims are required for pricing access.";
                return false;
            }

            if (!hasTenantHeader)
            {
                validationError = "Tenant/store scope headers are required for pricing access.";
                return false;
            }

            if (!hasStoreHeader)
            {
                validationError = "Tenant/store scope headers are required for pricing access.";
                return false;
            }

            var tenantMatches = string.Equals(claimTenant, headerTenant, StringComparison.OrdinalIgnoreCase);
            if (!tenantMatches)
            {
                validationError = "Tenant scope mismatch.";
                return false;
            }

            var storeAllowed = allowedStores.Contains(headerStore, StringComparer.OrdinalIgnoreCase);
            if (!storeAllowed)
            {
                validationError = "Unauthorized store access.";
                return false;
            }

            tenantName = claimTenant;
            storeCode = headerStore;
            validationError = string.Empty;
            return true;
        }
    }
}
