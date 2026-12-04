using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.Interfaces
{
    public interface IStoreConfigurationProvider
    {
        Task<string> GetConfigurationJsonAsync(string tenantName, string storeCode, CancellationToken cancellationToken = default);
    }
}
