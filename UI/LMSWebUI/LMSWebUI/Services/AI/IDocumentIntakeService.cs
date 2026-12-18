using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace LMSWebUI.Services.AI
{
    public interface IDocumentIntakeService
    {
        Task<DocumentIntakeResult> StoreAsync(IFormFile file, CancellationToken cancellationToken);
    }

    public sealed record DocumentIntakeResult(
        string DocumentId,
        string OriginalFileName,
        string StoredFileName,
        string ContentType,
        long Length,
        string Extension,
        int ExtractedCharacterCount,
        int ChunkCount);
}
