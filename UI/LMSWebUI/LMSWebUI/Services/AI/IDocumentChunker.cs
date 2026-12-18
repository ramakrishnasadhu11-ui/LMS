using System.Collections.Generic;

namespace LMSWebUI.Services.AI
{
    public interface IDocumentChunker
    {
        IReadOnlyList<DocumentChunk> Chunk(string text);
    }

    public sealed record DocumentChunk(int Sequence, string Text);
}
