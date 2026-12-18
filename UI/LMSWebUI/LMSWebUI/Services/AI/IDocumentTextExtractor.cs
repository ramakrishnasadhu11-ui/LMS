using System.Threading;
using System.Threading.Tasks;

namespace LMSWebUI.Services.AI
{
    public interface IDocumentTextExtractor
    {
        Task<DocumentTextExtractionResult> ExtractAsync(
            string filePath,
            string extension,
            CancellationToken cancellationToken);
    }

    public sealed record DocumentTextExtractionResult(string Text);
}
