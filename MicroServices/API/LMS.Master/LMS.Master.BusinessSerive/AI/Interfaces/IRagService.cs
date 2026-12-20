using System.Threading;
using System.Threading.Tasks;
using LMS.Master.DTO.AI;

namespace LMS.Master.BusinessSerive.AI.Interfaces
{
    public interface IRagService
    {
        Task<RagAnswerResult> AnswerAsync(
            RagQuestionRequest request,
            CancellationToken cancellationToken);

        Task<RagAnswerWithEvidenceResult> AnswerWithEvidenceAsync(
            RagQuestionRequest request,
            CancellationToken cancellationToken,
            bool generateAnswer = true);
    }
}
