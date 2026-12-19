using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.DTO.AI;

namespace LMS.Master.BusinessSerive.AI.Interfaces
{
    public interface IChatCompletionService
    {
        Task<string> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            CancellationToken cancellationToken);
    }
}
