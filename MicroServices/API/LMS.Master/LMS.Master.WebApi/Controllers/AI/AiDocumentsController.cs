using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace LMS.Master.WebApi.Controllers.AI
{
    [Authorize]
    [ApiController]
    [Route("api/ai/documents")]
    public sealed class AiDocumentsController : ControllerBase
    {
        private readonly IDocumentIntakeService _documentIntakeService;
        private readonly ILogger<AiDocumentsController> _logger;

        public AiDocumentsController(
            IDocumentIntakeService documentIntakeService,
            ILogger<AiDocumentsController> logger)
        {
            _documentIntakeService = documentIntakeService;
            _logger = logger;
        }

        [HttpPost]
        [Consumes("multipart/form-data")]
        [RequestFormLimits(MultipartBodyLengthLimit = 26_214_400)]
        public async Task<IActionResult> Upload(
            IFormFile file,
            CancellationToken cancellationToken)
        {
            try
            {
                var result = await _documentIntakeService.StoreAsync(file, cancellationToken);
                return Ok(result);
            }
            catch (InvalidDataException exception)
            {
                _logger.LogWarning(
                    exception,
                    "Validation failed while handling POST /api/ai/documents. FileName: {FileName}, FileLength: {FileLength}.",
                    file is null ? null : Path.GetFileName(file.FileName),
                    file?.Length ?? 0);
                return BadRequest(new { error = exception.Message });
            }
            catch (InvalidOperationException exception)
            {
                _logger.LogWarning(
                    exception,
                    "Operation rejected while handling POST /api/ai/documents. FileName: {FileName}, FileLength: {FileLength}.",
                    file is null ? null : Path.GetFileName(file.FileName),
                    file?.Length ?? 0);
                return NotFound(new { error = exception.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected exception while handling POST /api/ai/documents.");
                return StatusCode(StatusCodes.Status500InternalServerError, new { error = "An unexpected error occurred." });
            }
        }
    }
}
