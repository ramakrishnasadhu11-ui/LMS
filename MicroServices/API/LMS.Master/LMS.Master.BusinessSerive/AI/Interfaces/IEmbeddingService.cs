using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.AI.Interfaces
{
    public interface IEmbeddingService
    {
        Task<IReadOnlyList<float[]>> CreateEmbeddingsAsync(
            IReadOnlyList<string> inputs,
            CancellationToken cancellationToken);
    }
}
