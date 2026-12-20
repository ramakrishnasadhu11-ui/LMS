using System.Threading;
using System.Threading.Tasks;
using LMS.Master.DTO.AI;

namespace LMS.Master.BusinessSerive.AI.Interfaces
{
    public interface IBusinessAnalyticsService
    {
        Task<ScopedBusinessAnalyticsResult> GetScopedAnalyticsAsync(
            BusinessAnalyticsQuery query,
            CancellationToken cancellationToken);
    }
}
