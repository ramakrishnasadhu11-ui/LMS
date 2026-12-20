using System.Collections.Generic;

namespace LMS.Master.DTO.AI
{
    public sealed record RagQuestionRequest(string Question);

    public sealed record RagEvidenceChunk(
        string DocumentId,
        string FileName,
        int ChunkSequence,
        string Text,
        double Similarity);

    public sealed record RagSource(
        string DocumentId,
        string FileName,
        int ChunkSequence,
        double Similarity);

    public sealed record RagAnswerResult(
        string Answer,
        IReadOnlyList<RagSource> Sources);

    public sealed record RagAnswerWithEvidenceResult(
        string Answer,
        IReadOnlyList<RagSource> Sources,
        IReadOnlyList<RagEvidenceChunk> RetrievedChunks);
}
