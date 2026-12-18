using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LMSWebUI.Data;
using LMSWebUI.Models.AI;
using LMSWebUI.Services.AI;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LMSWebUI.Tests
{
    public sealed class DocumentIngestionOwnershipTests
    {
        [Fact]
        public async Task SaveAsync_RejectsChunkFromDifferentTenant()
        {
            var options = new DbContextOptionsBuilder<AiDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;

            await using var dbContext = new AiDbContext(options);
            var store = new DocumentIngestionStore(dbContext);
            var document = new AiDocument
            {
                Id = "document-1",
                TenantId = "tenant-a",
                OriginalFileName = "knowledge.pdf",
                StoredFileName = "document-1.pdf",
                ContentType = "application/pdf",
                Extension = ".pdf",
                Status = "Embedded",
                CreatedUtc = DateTime.UtcNow,
                Chunks = new List<AiDocumentChunk>
                {
                    new()
                    {
                        TenantId = "tenant-b",
                        AiDocumentId = "document-1",
                        Sequence = 0,
                        Text = "content",
                        EmbeddingStatus = "Completed",
                        EmbeddingJson = "[1]",
                        EmbeddingDimensions = 1,
                        CreatedUtc = DateTime.UtcNow
                    }
                }
            };

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                store.SaveAsync(document, CancellationToken.None));
        }
    }
}
