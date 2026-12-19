using System;
using System.Collections.Generic;

namespace LMS.Master.DTO.Entity
{
    public sealed class AiDocument
    {
        public string Id { get; set; } = string.Empty;
        public string TenantId { get; init; } = string.Empty;
        public string OriginalFileName { get; set; } = string.Empty;
        public string StoredFileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public string Extension { get; set; } = string.Empty;
        public long FileSizeBytes { get; set; }
        public int ExtractedCharacterCount { get; set; }
        public int ChunkCount { get; set; }
        public string? TenantName { get; set; }
        public string? UploadedByUserId { get; set; }
        public string Status { get; set; } = "Extracted";
        public DateTime CreatedUtc { get; set; }

        public ICollection<AiDocumentChunk> Chunks { get; set; } = new List<AiDocumentChunk>();
    }
}
