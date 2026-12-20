using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.DTO;
using ModelContextProtocol.Server;

namespace LMS.Master.WebApi.Services.MCP
{
    [McpServerToolType]
    public sealed class LaundryPricingMcpTools
    {
        private readonly IScopedLaundryPricingService _scopedLaundryPricingService;

        public LaundryPricingMcpTools(
            IScopedLaundryPricingService scopedLaundryPricingService)
        {
            _scopedLaundryPricingService = scopedLaundryPricingService ?? throw new ArgumentNullException(nameof(scopedLaundryPricingService));
        }

        [McpServerTool(Name = "get_laundry_item_prices")]
        [Description("Returns read-only laundry item pricing for the authenticated tenant and selected store.")]
        public async Task<LaundryPricingToolResponse> GetLaundryItemPricesAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var scopedPricing = await _scopedLaundryPricingService.GetScopedPricesAsync(cancellationToken);
            if (!scopedPricing.Success)
            {
                return LaundryPricingToolResponse.Fail(scopedPricing.Message);
            }

            var items = scopedPricing.Prices
                .Where(x => x != null)
                .Select(x => new LaundryPricingToolItem(
                    x.ServiceType ?? string.Empty,
                    x.Category ?? string.Empty,
                    x.ItemName ?? string.Empty,
                    x.UnitPrice))
                .OrderBy(x => x.ServiceType, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Category, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.ItemName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return LaundryPricingToolResponse.Ok(scopedPricing.TenantName, scopedPricing.StoreCode, items);
        }
    }

    public sealed record LaundryPricingToolItem(
        string ServiceType,
        string Category,
        string ItemName,
        decimal UnitPrice);

    public sealed record LaundryPricingToolResponse(
        bool Success,
        string Message,
        string TenantName,
        string StoreCode,
        IReadOnlyList<LaundryPricingToolItem> Prices)
    {
        public static LaundryPricingToolResponse Ok(string tenantName, string storeCode, IReadOnlyList<LaundryPricingToolItem> prices)
        {
            return new LaundryPricingToolResponse(
                true,
                string.Empty,
                tenantName,
                storeCode,
                prices ?? Array.Empty<LaundryPricingToolItem>());
        }

        public static LaundryPricingToolResponse Fail(string message)
        {
            return new LaundryPricingToolResponse(
                false,
                string.IsNullOrWhiteSpace(message) ? "Pricing lookup failed." : message,
                string.Empty,
                string.Empty,
                Array.Empty<LaundryPricingToolItem>());
        }
    }
}
