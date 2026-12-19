using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.BusinessSerive.Data;
using LMS.Master.DTO.AI;
using Microsoft.EntityFrameworkCore;

namespace LMS.Master.BusinessSerive.AI.Services
{
    public sealed class DocumentChunkRetriever : IDocumentChunkRetriever
    {
        private readonly AiDbContext _dbContext;
        private readonly ITenantContext _tenantContext;

        public DocumentChunkRetriever(
            AiDbContext dbContext,
            ITenantContext tenantContext)
        {
            _dbContext = dbContext;
            _tenantContext = tenantContext;
        }

        public async Task<IReadOnlyList<RetrievedDocumentChunk>> RetrieveAsync(
            IReadOnlyList<float> queryEmbedding,
            int topK,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(queryEmbedding);
            if (queryEmbedding.Count == 0)
            {
                return Array.Empty<RetrievedDocumentChunk>();
            }

            var candidates = await _dbContext.AiDocumentChunks
                .AsNoTracking()
                .Include(chunk => chunk.Document)
                .Where(chunk => chunk.EmbeddingStatus == "Completed"
                    && chunk.EmbeddingJson != null
                    && chunk.TenantId == _tenantContext.TenantId
                    && chunk.Document.TenantId == _tenantContext.TenantId
                    && chunk.Document.Status == "Embedded")
                .Select(chunk => new
                {
                    chunk.AiDocumentId,
                    FileName = chunk.Document.OriginalFileName,
                    chunk.Sequence,
                    chunk.Text,
                    chunk.EmbeddingJson
                })
                .ToListAsync(cancellationToken);

            var limit = Math.Clamp(topK, 1, 20);
            return candidates
                .Select(candidate =>
                {
                    var embedding = JsonSerializer.Deserialize<float[]>(candidate.EmbeddingJson!);
                    return embedding is null || embedding.Length != queryEmbedding.Count
                        ? null
                        : new RetrievedDocumentChunk(
                            candidate.AiDocumentId,
                            candidate.FileName,
                            candidate.Sequence,
                            candidate.Text,
                            CosineSimilarity(queryEmbedding, embedding));
                })
                .Where(result => result != null)
                .Select(result => result!)
                .OrderByDescending(result => result.Similarity)
                .Take(limit)
                .ToList();
        }

        private static double CosineSimilarity(
            IReadOnlyList<float> left,
            IReadOnlyList<float> right)
        {
            double dot = 0;
            double leftMagnitude = 0;
            double rightMagnitude = 0;

            for (var index = 0; index < left.Count; index++)
            {
                dot += left[index] * right[index];
                leftMagnitude += left[index] * left[index];
                rightMagnitude += right[index] * right[index];
            }

            if (leftMagnitude == 0 || rightMagnitude == 0)
            {
                return 0;
            }

            return dot / (Math.Sqrt(leftMagnitude) * Math.Sqrt(rightMagnitude));
        }
    }
}
