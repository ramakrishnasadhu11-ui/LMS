using System;

namespace LMS.Master.DTO.Entity
{
    public sealed class AiDocumentChunk
    {
        public long Id { get; set; }
        public string AiDocumentId { get; set; } = string.Empty;
        public string TenantId { get; init; } = string.Empty;
        public int Sequence { get; set; }
        public string Text { get; set; } = string.Empty;
        public string EmbeddingStatus { get; set; } = "Pending";
        public string? EmbeddingJson { get; set; }
        public int? EmbeddingDimensions { get; set; }
        public DateTime CreatedUtc { get; set; }

        public AiDocument Document { get; set; } = null!;
    }
}
