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
    public sealed class DocumentChunkRetrieverTenantTests
    {
        [Fact]
        public async Task RetrieveAsync_ReturnsOnlyChunksForCurrentTenant()
        {
            var options = new DbContextOptionsBuilder<AiDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;

            await using (var seedContext = new AiDbContext(options))
            {
                seedContext.AiDocuments.AddRange(
                    CreateDocument("document-a", "tenant-a", "tenant-a content", 1),
                    CreateDocument("document-b", "tenant-b", "tenant-b content", 1));
                await seedContext.SaveChangesAsync();
            }

            await using var dbContext = new AiDbContext(options);
            var retriever = new DocumentChunkRetriever(
                dbContext,
                new FixedTenantContext("tenant-a"));

            var results = await retriever.RetrieveAsync(
                new[] { 1f },
                10,
                CancellationToken.None);

            var result = Assert.Single(results);
            Assert.Equal("document-a", result.DocumentId);
            Assert.Equal("tenant-a content", result.Text);
        }

        private static AiDocument CreateDocument(
            string documentId,
            string tenantId,
            string text,
            float embedding)
        {
            return new AiDocument
            {
                Id = documentId,
                TenantId = tenantId,
                OriginalFileName = documentId + ".txt",
                StoredFileName = documentId + ".txt",
                ContentType = "text/plain",
                Extension = ".txt",
                Status = "Embedded",
                CreatedUtc = DateTime.UtcNow,
                Chunks = new List<AiDocumentChunk>
                {
                    new()
                    {
                        AiDocumentId = documentId,
                        TenantId = tenantId,
                        Sequence = 0,
                        Text = text,
                        EmbeddingStatus = "Completed",
                        EmbeddingJson = $"[{embedding}]",
                        EmbeddingDimensions = 1,
                        CreatedUtc = DateTime.UtcNow
                    }
                }
            };
        }

        private sealed class FixedTenantContext : ITenantContext
        {
            public FixedTenantContext(string tenantId) => TenantId = tenantId;

            public string TenantId { get; }
        }
    }
}
