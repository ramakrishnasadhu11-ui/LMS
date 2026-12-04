using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.Interfaces
{
    public interface IInspectionNotificationDispatcher
    {
        Task<bool> DispatchAsync(string tenantName, string storeCode, long notificationId, int leaseSeconds = 300, CancellationToken cancellationToken = default);
    }
}
