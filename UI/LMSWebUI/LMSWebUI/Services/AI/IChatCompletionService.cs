using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LMSWebUI.Services.AI
{
    public interface IChatCompletionService
    {
        Task<string> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            CancellationToken cancellationToken);
    }

    public sealed record ChatMessage(string Role, string Content);
}
