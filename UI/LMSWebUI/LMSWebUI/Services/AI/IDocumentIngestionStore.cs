using System.Threading;
using System.Threading.Tasks;
using LMSWebUI.Models.AI;

namespace LMSWebUI.Services.AI
{
    public interface IDocumentIngestionStore
    {
        Task SaveAsync(AiDocument document, CancellationToken cancellationToken);
    }
}
