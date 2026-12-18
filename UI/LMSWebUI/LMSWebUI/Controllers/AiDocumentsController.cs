using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LMSWebUI.Services.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace LMSWebUI.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/ai/documents")]
    public sealed class AiDocumentsController : ControllerBase
    {
        private readonly IDocumentIntakeService _documentIntakeService;

        public AiDocumentsController(IDocumentIntakeService documentIntakeService)
        {
            _documentIntakeService = documentIntakeService;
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
                return BadRequest(new { error = exception.Message });
            }
            catch (InvalidOperationException exception)
            {
                return NotFound(new { error = exception.Message });
            }
        }
    }
}
