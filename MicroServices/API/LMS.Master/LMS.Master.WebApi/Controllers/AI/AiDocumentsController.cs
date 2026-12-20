using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.BusinessSerive.Data;
using LMS.Master.DTO.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LMS.Master.WebApi.Controllers.AI
{
    [Authorize]
    [ApiController]
    [Route("api/ai/documents")]
    public sealed class AiDocumentsController : ControllerBase
    {
        private const int DefaultPageSize = 10;
        private const int MaxPageSize = 100;

        private readonly IDocumentIntakeService _documentIntakeService;
        private readonly ITenantContext _tenantContext;
        private readonly AiDbContext _aiDbContext;
        private readonly ILogger<AiDocumentsController> _logger;

        public AiDocumentsController(
            IDocumentIntakeService documentIntakeService,
            ITenantContext tenantContext,
            AiDbContext aiDbContext,
            ILogger<AiDocumentsController> logger)
        {
            _documentIntakeService = documentIntakeService;
            _tenantContext = tenantContext;
            _aiDbContext = aiDbContext;
            _logger = logger;
        }

        [HttpGet]
        [ProducesResponseType(typeof(AiDocumentListResponseDto), StatusCodes.Status200OK)]
        public async Task<ActionResult<AiDocumentListResponseDto>> List(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = DefaultPageSize,
            [FromQuery] string search = null,
            CancellationToken cancellationToken = default)
        {
            var safePage = page < 1 ? 1 : page;
            var safePageSize = pageSize < 1 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);
            var normalizedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
            var tenantId = _tenantContext.TenantId;

            var query = _aiDbContext.AiDocuments
                .AsNoTracking()
                .Where(x => x.TenantId == tenantId);

            if (!string.IsNullOrWhiteSpace(normalizedSearch))
            {
                query = query.Where(x => EF.Functions.Like(x.OriginalFileName, $"%{normalizedSearch}%"));
            }

            var totalCount = await query.CountAsync(cancellationToken);

            var documents = await query
                .OrderByDescending(x => x.CreatedUtc)
                .ThenByDescending(x => x.Id)
                .Select(x => new AiDocumentListItemDto(
                    x.Id,
                    x.OriginalFileName,
                    x.CreatedUtc,
                    _aiDbContext.AiDocumentChunks.Count(chunk => chunk.AiDocumentId == x.Id && chunk.TenantId == tenantId)))
                .Skip((safePage - 1) * safePageSize)
                .Take(safePageSize)
                .ToListAsync(cancellationToken);

            return Ok(new AiDocumentListResponseDto(
                totalCount,
                safePage,
                safePageSize,
                documents));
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
