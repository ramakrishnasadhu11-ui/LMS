using System.Collections.Generic;
using LMS.Master.DTO.AI;

namespace LMS.Master.BusinessSerive.AI.Interfaces
{
    public interface IDocumentChunker
    {
        IReadOnlyList<DocumentChunk> Chunk(string text);
    }
}
