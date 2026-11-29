using LMS.Master.DTO;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.Interfaces
{
    public interface INotificationOutboxService
    {
        Task<NotificationOutboxDto> CreateOrGetAsync(string tenantName, string storeCode, NotificationOutboxCreateRequestDto request, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> ClaimAsync(string tenantName, string storeCode, long id, int leaseSeconds, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> MarkSentAsync(string tenantName, string storeCode, long id, string claimToken, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> MarkFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, CancellationToken cancellationToken = default);
    }
}
