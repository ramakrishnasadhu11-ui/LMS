using LMS.Master.DTO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.Interfaces
{
    public interface INotificationOutboxService
    {
        Task<NotificationOutboxDto> CreateOrGetAsync(string tenantName, string storeCode, NotificationOutboxCreateRequestDto request, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<long>> FindPendingInspectionIdsAsync(string tenantName, string storeCode, int batchSize, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<NotificationOutboxDto>> FindPendingInspectionAsync(int batchSize, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> ClaimInspectionAsync(string tenantName, string storeCode, long id, int leaseSeconds, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> RenewInspectionClaimAsync(string tenantName, string storeCode, long id, string claimToken, int leaseSeconds, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> MarkInspectionSentAsync(string tenantName, string storeCode, long id, string claimToken, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> MarkInspectionFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> MarkInspectionTerminalFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> ClaimAsync(string tenantName, string storeCode, long id, int leaseSeconds, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> MarkSentAsync(string tenantName, string storeCode, long id, string claimToken, CancellationToken cancellationToken = default);
        Task<NotificationOutboxDto> MarkFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<NotificationOutboxRecipientDto>> InitializeInspectionRecipientsAsync(long notificationId, string tenantName, string storeCode, IReadOnlyList<NotificationOutboxRecipientDto> recipients, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<NotificationOutboxRecipientDto>> GetInspectionRecipientsAsync(long notificationId, string tenantName, string storeCode, CancellationToken cancellationToken = default);
        Task<NotificationOutboxRecipientDto> ClaimInspectionRecipientAsync(long notificationId, string tenantName, string storeCode, long recipientId, int leaseSeconds, CancellationToken cancellationToken = default);
        Task<NotificationOutboxRecipientDto> RenewInspectionRecipientClaimAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, int leaseSeconds, CancellationToken cancellationToken = default);
        Task<NotificationOutboxRecipientDto> MarkInspectionRecipientSentAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, CancellationToken cancellationToken = default);
        Task<NotificationOutboxRecipientDto> MarkInspectionRecipientFailedAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, string lastError, CancellationToken cancellationToken = default);
    }
}
