using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.BusinessSerive.Data;
using LMS.Master.DTO.Entity;
using Microsoft.EntityFrameworkCore;

namespace LMS.Master.BusinessSerive.AI.Services
{
    public sealed class DocumentIngestionStore : IDocumentIngestionStore
    {
        private readonly AiDbContext _dbContext;

        public DocumentIngestionStore(AiDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        public async Task SaveAsync(
            AiDocument document,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(document);

            if (string.IsNullOrWhiteSpace(document.TenantId)
                || document.Chunks.Any(chunk => !string.Equals(chunk.TenantId, document.TenantId, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("Document and chunk tenant ownership must match.");
            }

            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                _dbContext.AiDocuments.Add(document);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                await transaction.RollbackAsync(cancellationToken);
                throw;
            }
        }
    }
}
