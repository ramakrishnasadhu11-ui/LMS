using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.BusinessSerive.Data;
using LMS.Master.DTO.AI;
using LMS.Master.DTO.Entity;
using LMS.Master.WebApi.Controllers.AI;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class AiDocumentsControllerListTests
    {
        [Fact]
        public async Task List_ReturnsOnlyAuthenticatedTenantDocuments()
        {
            var dbName = $"AiDocumentsList_{Guid.NewGuid():N}";
            await using var db = CreateContext(dbName);
            await db.Database.EnsureCreatedAsync();

            var now = DateTime.UtcNow;
            db.AiDocuments.Add(new AiDocument
            {
                Id = "doc-a",
                TenantId = "tenant-a",
                OriginalFileName = "tenant-a-file.pdf",
                StoredFileName = "doc-a.pdf",
                ContentType = "application/pdf",
                Extension = ".pdf",
                FileSizeBytes = 120,
                ExtractedCharacterCount = 100,
                ChunkCount = 2,
                Status = "Embedded",
                CreatedUtc = now.AddMinutes(-1)
            });
            db.AiDocuments.Add(new AiDocument
            {
                Id = "doc-b",
                TenantId = "tenant-b",
                OriginalFileName = "tenant-b-file.pdf",
                StoredFileName = "doc-b.pdf",
                ContentType = "application/pdf",
                Extension = ".pdf",
                FileSizeBytes = 120,
                ExtractedCharacterCount = 100,
                ChunkCount = 1,
                Status = "Embedded",
                CreatedUtc = now
            });

            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-a", TenantId = "tenant-a", Sequence = 0, Text = "a", EmbeddingStatus = "Completed", CreatedUtc = now });
            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-a", TenantId = "tenant-a", Sequence = 1, Text = "b", EmbeddingStatus = "Completed", CreatedUtc = now });
            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-b", TenantId = "tenant-b", Sequence = 0, Text = "c", EmbeddingStatus = "Completed", CreatedUtc = now });
            await db.SaveChangesAsync();

            var controller = CreateController(db, "tenant-a");
            var action = await controller.List(1, 10, null, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var payload = Assert.IsType<AiDocumentListResponseDto>(ok.Value);
            Assert.Equal(1, payload.TotalCount);
            Assert.Single(payload.Documents);
            Assert.Equal("doc-a", payload.Documents[0].DocumentId);
            Assert.Equal(2, payload.Documents[0].ChunkCount);

            await db.Database.EnsureDeletedAsync();
        }

        [Fact]
        public async Task List_SameTenantDocumentsAreVisibleAcrossStoreUsageModel()
        {
            var dbName = $"AiDocumentsList_{Guid.NewGuid():N}";
            await using var db = CreateContext(dbName);
            await db.Database.EnsureCreatedAsync();

            var now = DateTime.UtcNow;
            db.AiDocuments.Add(new AiDocument
            {
                Id = "doc-store-a",
                TenantId = "tenant-shared",
                TenantName = "tenant-shared",
                OriginalFileName = "store-a-pricing.xlsx",
                StoredFileName = "doc-store-a.xlsx",
                ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                Extension = ".xlsx",
                FileSizeBytes = 150,
                ExtractedCharacterCount = 200,
                ChunkCount = 1,
                Status = "Embedded",
                CreatedUtc = now.AddMinutes(-10)
            });
            db.AiDocuments.Add(new AiDocument
            {
                Id = "doc-store-b",
                TenantId = "tenant-shared",
                TenantName = "tenant-shared",
                OriginalFileName = "store-b-policy.pdf",
                StoredFileName = "doc-store-b.pdf",
                ContentType = "application/pdf",
                Extension = ".pdf",
                FileSizeBytes = 220,
                ExtractedCharacterCount = 300,
                ChunkCount = 2,
                Status = "Embedded",
                CreatedUtc = now
            });

            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-store-a", TenantId = "tenant-shared", Sequence = 0, Text = "a", EmbeddingStatus = "Completed", CreatedUtc = now });
            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-store-b", TenantId = "tenant-shared", Sequence = 0, Text = "b", EmbeddingStatus = "Completed", CreatedUtc = now });
            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-store-b", TenantId = "tenant-shared", Sequence = 1, Text = "c", EmbeddingStatus = "Completed", CreatedUtc = now });
            await db.SaveChangesAsync();

            var controller = CreateController(db, "tenant-shared");
            var action = await controller.List(1, 10, null, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var payload = Assert.IsType<AiDocumentListResponseDto>(ok.Value);
            Assert.Equal(2, payload.TotalCount);
            Assert.Equal(2, payload.Documents.Count);
            Assert.Equal("doc-store-b", payload.Documents[0].DocumentId);
            Assert.Equal("doc-store-a", payload.Documents[1].DocumentId);

            await db.Database.EnsureDeletedAsync();
        }

        [Fact]
        public async Task List_AppliesSearchPaginationAndChunkCounts()
        {
            var dbName = $"AiDocumentsList_{Guid.NewGuid():N}";
            await using var db = CreateContext(dbName);
            await db.Database.EnsureCreatedAsync();

            var now = DateTime.UtcNow;
            db.AiDocuments.Add(new AiDocument
            {
                Id = "doc-1",
                TenantId = "tenant-1",
                OriginalFileName = "invoice-policy.pdf",
                StoredFileName = "doc-1.pdf",
                ContentType = "application/pdf",
                Extension = ".pdf",
                FileSizeBytes = 100,
                ExtractedCharacterCount = 120,
                ChunkCount = 3,
                Status = "Embedded",
                CreatedUtc = now.AddMinutes(-2)
            });
            db.AiDocuments.Add(new AiDocument
            {
                Id = "doc-2",
                TenantId = "tenant-1",
                OriginalFileName = "invoice-guide.xlsx",
                StoredFileName = "doc-2.xlsx",
                ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                Extension = ".xlsx",
                FileSizeBytes = 100,
                ExtractedCharacterCount = 120,
                ChunkCount = 1,
                Status = "Embedded",
                CreatedUtc = now.AddMinutes(-1)
            });
            db.AiDocuments.Add(new AiDocument
            {
                Id = "doc-3",
                TenantId = "tenant-1",
                OriginalFileName = "terms.docx",
                StoredFileName = "doc-3.docx",
                ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                Extension = ".docx",
                FileSizeBytes = 100,
                ExtractedCharacterCount = 120,
                ChunkCount = 2,
                Status = "Embedded",
                CreatedUtc = now
            });

            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-1", TenantId = "tenant-1", Sequence = 0, Text = "a", EmbeddingStatus = "Completed", CreatedUtc = now });
            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-1", TenantId = "tenant-1", Sequence = 1, Text = "b", EmbeddingStatus = "Completed", CreatedUtc = now });
            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-1", TenantId = "tenant-1", Sequence = 2, Text = "c", EmbeddingStatus = "Completed", CreatedUtc = now });
            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-2", TenantId = "tenant-1", Sequence = 0, Text = "d", EmbeddingStatus = "Completed", CreatedUtc = now });
            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-3", TenantId = "tenant-1", Sequence = 0, Text = "e", EmbeddingStatus = "Completed", CreatedUtc = now });
            db.AiDocumentChunks.Add(new AiDocumentChunk { AiDocumentId = "doc-3", TenantId = "tenant-1", Sequence = 1, Text = "f", EmbeddingStatus = "Completed", CreatedUtc = now });
            await db.SaveChangesAsync();

            var controller = CreateController(db, "tenant-1");

            var filtered = await controller.List(1, 10, "invoice", CancellationToken.None);
            var filteredOk = Assert.IsType<OkObjectResult>(filtered.Result);
            var filteredPayload = Assert.IsType<AiDocumentListResponseDto>(filteredOk.Value);
            Assert.Equal(2, filteredPayload.TotalCount);
            Assert.Equal(2, filteredPayload.Documents.Count);
            Assert.Equal("doc-2", filteredPayload.Documents[0].DocumentId);
            Assert.Equal(1, filteredPayload.Documents[0].ChunkCount);

            var paged = await controller.List(2, 1, null, CancellationToken.None);
            var pagedOk = Assert.IsType<OkObjectResult>(paged.Result);
            var pagedPayload = Assert.IsType<AiDocumentListResponseDto>(pagedOk.Value);
            Assert.Equal(3, pagedPayload.TotalCount);
            Assert.Single(pagedPayload.Documents);
            Assert.Equal("doc-2", pagedPayload.Documents[0].DocumentId);

            await db.Database.EnsureDeletedAsync();
        }

        [Fact]
        public async Task List_HandlesEmptyAndInvalidPaginationSafely()
        {
            var dbName = $"AiDocumentsList_{Guid.NewGuid():N}";
            await using var db = CreateContext(dbName);
            await db.Database.EnsureCreatedAsync();

            var controller = CreateController(db, "tenant-empty");
            var action = await controller.List(0, 0, null, CancellationToken.None);

            var ok = Assert.IsType<OkObjectResult>(action.Result);
            var payload = Assert.IsType<AiDocumentListResponseDto>(ok.Value);
            Assert.Equal(0, payload.TotalCount);
            Assert.Empty(payload.Documents);
            Assert.Equal(1, payload.Page);
            Assert.Equal(10, payload.PageSize);

            await db.Database.EnsureDeletedAsync();
        }

        private static AiDocumentsController CreateController(AiDbContext db, string tenantId)
        {
            var intake = new Mock<IDocumentIntakeService>(MockBehavior.Strict);
            var tenantContext = new Mock<ITenantContext>(MockBehavior.Strict);
            tenantContext.SetupGet(x => x.TenantId).Returns(tenantId);

            return new AiDocumentsController(
                intake.Object,
                tenantContext.Object,
                db,
                NullLogger<AiDocumentsController>.Instance);
        }

        private static AiDbContext CreateContext(string dbName)
        {
            var options = new DbContextOptionsBuilder<AiDbContext>()
                .UseSqlServer($"Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;Initial Catalog={dbName};TrustServerCertificate=True;MultipleActiveResultSets=True")
                .Options;
            return new AiDbContext(options);
        }
    }
}