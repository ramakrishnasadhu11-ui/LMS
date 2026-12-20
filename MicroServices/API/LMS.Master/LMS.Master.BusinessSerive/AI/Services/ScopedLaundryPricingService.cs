using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.DTO;
using Microsoft.AspNetCore.Http;

namespace LMS.Master.BusinessSerive.AI.Services
{
    public sealed class ScopedLaundryPricingService : IScopedLaundryPricingService
    {
        private readonly ICustomer _customer;
        private readonly IHttpContextAccessor _httpContextAccessor;

        public ScopedLaundryPricingService(
            ICustomer customer,
            IHttpContextAccessor httpContextAccessor)
        {
            _customer = customer ?? throw new ArgumentNullException(nameof(customer));
            _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
        }

        public async Task<ScopedLaundryPricingResult> GetScopedPricesAsync(CancellationToken cancellationToken)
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

            var result = await _customer.GetLaundryItemPrices(tenantName, storeCode, includeInactive: false);

            if (result.StatusCode != HttpStatusCode.OK)
            {
                return Fail($"Pricing lookup failed with status {(int)result.StatusCode}.");
            }

            var prices = result.ResultSet as IEnumerable<LaundryItemPriceDto>
                ?? Enumerable.Empty<LaundryItemPriceDto>();

            var scopedPrices = prices
                .Where(x => x != null)
                .Select(x => x!)
                .OrderBy(x => x.ServiceType, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.ItemName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new ScopedLaundryPricingResult(
                true,
                string.Empty,
                tenantName,
                storeCode,
                scopedPrices);
        }

        private static ScopedLaundryPricingResult Fail(string message)
        {
            return new ScopedLaundryPricingResult(
                false,
                string.IsNullOrWhiteSpace(message) ? "Pricing lookup failed." : message,
                string.Empty,
                string.Empty,
                Array.Empty<LaundryItemPriceDto>());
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
