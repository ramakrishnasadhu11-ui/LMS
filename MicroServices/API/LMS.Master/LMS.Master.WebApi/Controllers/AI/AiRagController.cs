using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.DTO.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace LMS.Master.WebApi.Controllers.AI
{
    [Authorize]
    [ApiController]
    [Route("api/ai")]
    public sealed class AiRagController : ControllerBase
    {
        private readonly IHybridAiAnswerService _hybridAiAnswerService;

        public AiRagController(IHybridAiAnswerService hybridAiAnswerService)
        {
            _hybridAiAnswerService = hybridAiAnswerService;
        }

        [HttpPost("ask")]
        [ProducesResponseType(typeof(RagResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
        public async Task<ActionResult<RagResponse>> Ask(
            [FromBody] RagRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                var result = await _hybridAiAnswerService.AnswerAsync(
                    new RagQuestionRequest(request.Question),
                    cancellationToken);

                var response = new RagResponse
                {
                    Answer = result.Answer,
                    Sources = result.Sources
                        .Select(source => new RagResponseSource
                        {
                            DocumentId = source.DocumentId,
                            FileName = source.FileName,
                            ChunkSequence = source.ChunkSequence,
                            Similarity = source.Similarity
                        })
                        .ToList()
                };

                return Ok(response);
            }
            catch (ArgumentException exception)
            {
                return BadRequest(new ProblemDetails
                {
                    Title = "Invalid RAG request.",
                    Detail = exception.Message,
                    Status = StatusCodes.Status400BadRequest
                });
            }
            catch (InvalidOperationException exception)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
                {
                    Title = "RAG service unavailable.",
                    Detail = exception.Message,
                    Status = StatusCodes.Status503ServiceUnavailable
                });
            }
        }
    }
}
