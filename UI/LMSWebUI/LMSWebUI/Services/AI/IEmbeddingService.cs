using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LMSWebUI.Services.AI
{
    public interface IEmbeddingService
    {
        Task<IReadOnlyList<float[]>> CreateEmbeddingsAsync(
            IReadOnlyList<string> inputs,
            CancellationToken cancellationToken);
    }
}
