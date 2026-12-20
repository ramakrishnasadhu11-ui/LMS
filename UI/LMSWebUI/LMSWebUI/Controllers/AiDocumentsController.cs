using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using LMSWebUI.Models.AI;
using LMSWebUI.Services;
using LMSWebUI.Services.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace LMSWebUI.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/ai/documents")]
    public sealed class AiDocumentsController : ControllerBase
    {
        private readonly IAiMasterApiClient _aiMasterApiClient;
        private readonly ILogger<AiDocumentsController> _logger;

        public AiDocumentsController(
            IAiMasterApiClient aiMasterApiClient,
            ILogger<AiDocumentsController> logger)
        {
            _aiMasterApiClient = aiMasterApiClient;
            _logger = logger;
        }

        [HttpGet("health")]
        public IActionResult Health()
        {
            _logger.LogInformation("AI documents health endpoint invoked.");
            return Ok(new
            {
                status = "OK",
                application = "LMSWebUI",
                controller = "AiDocumentsController"
            });
        }

        [HttpGet]
        [ProducesResponseType(typeof(AiDocumentListResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
        public async Task<IActionResult> List(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10,
            [FromQuery] string search = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var response = await _aiMasterApiClient.ListDocumentsAsync<AiDocumentListResponse>(
                    page,
                    pageSize,
                    search,
                    cancellationToken);

                return ToActionResult(response);
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.LogWarning(ex, "AI documents listing authentication validation failed before downstream call. ResponseFromMasterApi={ResponseFromMasterApi}", false);
                return Unauthorized(new ProblemDetails
                {
                    Title = "Authentication required.",
                    Detail = "Session expired. Please log in again.",
                    Status = StatusCodes.Status401Unauthorized
                });
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "AI documents listing downstream request failed. ResponseFromMasterApi={ResponseFromMasterApi}", false);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
                {
                    Title = "AI service unavailable.",
                    Detail = "Unable to reach the AI service.",
                    Status = StatusCodes.Status503ServiceUnavailable
                });
            }
        }

        [HttpPost]
        [Consumes("multipart/form-data")]
        [RequestFormLimits(MultipartBodyLengthLimit = 26_214_400)]
        public async Task<IActionResult> Upload(
            IFormFile file,
            CancellationToken cancellationToken)
        {
            _logger.LogWarning(
                "AI upload endpoint entered. HasFile={HasFile}; FileLength={FileLength}; ContentType={ContentType}",
                file is not null,
                file?.Length,
                file?.ContentType);

            if (file is null || file.Length == 0)
            {
                _logger.LogWarning("AI upload rejected due to missing or empty file.");
                return BadRequest(new { error = "A non-empty document is required." });
            }

            try
            {
                var response = await _aiMasterApiClient.UploadDocumentAsync<DocumentIntakeResult>(
                    file,
                    cancellationToken);

                _logger.LogWarning(
                    "AI upload downstream response received. ResponseFromMasterApi={ResponseFromMasterApi}; StatusCode={StatusCode}; ContentType={ContentType}; HasPayload={HasPayload}; RawContentLength={RawContentLength}",
                    true,
                    response.StatusCode,
                    response.ContentType,
                    response.Payload is not null,
                    response.RawContent?.Length);

                return ToActionResult(response);
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.LogWarning(ex, "AI upload authentication validation failed before downstream call. ResponseFromMasterApi={ResponseFromMasterApi}", false);
                return Unauthorized(new ProblemDetails
                {
                    Title = "Authentication required.",
                    Detail = "Session expired. Please log in again.",
                    Status = StatusCodes.Status401Unauthorized
                });
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "AI upload downstream request failed. ResponseFromMasterApi={ResponseFromMasterApi}", false);
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
                {
                    Title = "AI service unavailable.",
                    Detail = "Unable to reach the AI service.",
                    Status = StatusCodes.Status503ServiceUnavailable
                });
            }
        }

        private IActionResult ToActionResult<TResponse>(AiMasterApiResponse<TResponse> response)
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
