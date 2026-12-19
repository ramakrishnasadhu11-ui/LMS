using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using LMSWebUI.Models.AI;
using LMSWebUI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace LMSWebUI.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/ai")]
    public sealed class AiRagController : ControllerBase
    {
        private readonly IAiMasterApiClient _aiMasterApiClient;

        public AiRagController(IAiMasterApiClient aiMasterApiClient)
        {
            _aiMasterApiClient = aiMasterApiClient;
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
                var response = await _aiMasterApiClient.AskAsync<RagResponse>(
                    request,
                    cancellationToken);
                return ToActionResult(response);
            }
            catch (UnauthorizedAccessException)
            {
                return Unauthorized(new ProblemDetails
                {
                    Title = "Authentication required.",
                    Detail = "Session expired. Please log in again.",
                    Status = StatusCodes.Status401Unauthorized
                });
            }
            catch (HttpRequestException)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
                {
                    Title = "RAG service unavailable.",
                    Detail = "Unable to reach the AI service.",
                    Status = StatusCodes.Status503ServiceUnavailable
                });
            }
        }

        private ActionResult<RagResponse> ToActionResult(AiMasterApiResponse<RagResponse> response)
        {
            if (response.Payload is not null)
            {
                return StatusCode(response.StatusCode, response.Payload);
            }

            if (!string.IsNullOrWhiteSpace(response.RawContent))
            {
                return new ContentResult
                {
                    StatusCode = response.StatusCode,
                    ContentType = string.IsNullOrWhiteSpace(response.ContentType)
                        ? "application/json"
                        : response.ContentType,
                    Content = response.RawContent
                };
            }

            return StatusCode(response.StatusCode);
        }
    }
}
