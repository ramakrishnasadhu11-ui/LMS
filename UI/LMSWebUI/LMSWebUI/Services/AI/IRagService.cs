using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LMSWebUI.Services.AI
{
    public interface IRagService
    {
        Task<RagAnswerResult> AnswerAsync(
            RagQuestionRequest request,
            CancellationToken cancellationToken);
    }

    public sealed record RagQuestionRequest(string Question);

    public sealed record RagSource(
        string DocumentId,
        string FileName,
        int ChunkSequence,
        double Similarity);

    public sealed record RagAnswerResult(
        string Answer,
        IReadOnlyList<RagSource> Sources);
}
