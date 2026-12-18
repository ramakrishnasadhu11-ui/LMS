using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LMSWebUI.Services.AI
{
    public interface IDocumentChunkRetriever
    {
        Task<IReadOnlyList<RetrievedDocumentChunk>> RetrieveAsync(
            IReadOnlyList<float> queryEmbedding,
            int topK,
            CancellationToken cancellationToken);
    }

    public sealed record RetrievedDocumentChunk(
        string DocumentId,
        string FileName,
        int Sequence,
        string Text,
        double Similarity);
}
