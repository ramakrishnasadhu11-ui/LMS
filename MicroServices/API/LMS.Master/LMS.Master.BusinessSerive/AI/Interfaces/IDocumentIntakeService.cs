using System.Threading;
using System.Threading.Tasks;
using LMS.Master.DTO.AI;
using Microsoft.AspNetCore.Http;

namespace LMS.Master.BusinessSerive.AI.Interfaces
{
    public interface IDocumentIntakeService
    {
        Task<DocumentIntakeResult> StoreAsync(IFormFile file, CancellationToken cancellationToken);
    }
}
