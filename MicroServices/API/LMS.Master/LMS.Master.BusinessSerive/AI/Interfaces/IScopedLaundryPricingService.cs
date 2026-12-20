using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.DTO;

namespace LMS.Master.BusinessSerive.AI.Interfaces
{
    public interface IScopedLaundryPricingService
    {
        Task<ScopedLaundryPricingResult> GetScopedPricesAsync(CancellationToken cancellationToken);
    }

    public sealed record ScopedLaundryPricingResult(
        bool Success,
        string Message,
        string TenantName,
        string StoreCode,
        IReadOnlyList<LaundryItemPriceDto> Prices);
}
