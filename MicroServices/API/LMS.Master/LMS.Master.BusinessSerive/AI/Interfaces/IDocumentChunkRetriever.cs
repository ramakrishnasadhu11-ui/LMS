using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.DTO.AI;

namespace LMS.Master.BusinessSerive.AI.Interfaces
{
    public interface IDocumentChunkRetriever
    {
        Task<IReadOnlyList<RetrievedDocumentChunk>> RetrieveAsync(
            IReadOnlyList<float> queryEmbedding,
            int topK,
            CancellationToken cancellationToken);
    }
}
