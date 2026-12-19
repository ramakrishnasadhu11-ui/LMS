using System.Threading;
using System.Threading.Tasks;
using LMS.Master.DTO.Entity;

namespace LMS.Master.BusinessSerive.AI.Interfaces
{
    public interface IDocumentIngestionStore
    {
        Task SaveAsync(AiDocument document, CancellationToken cancellationToken);
    }
}
