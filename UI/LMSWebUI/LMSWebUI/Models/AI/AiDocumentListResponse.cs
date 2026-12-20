using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace LMSWebUI.Models.AI
{
    public sealed class AiDocumentListResponse
    {
        public int TotalCount { get; set; }

        public int Page { get; set; }

        public int PageSize { get; set; }

        public IReadOnlyList<AiDocumentListItem> Documents { get; set; } = Array.Empty<AiDocumentListItem>();
    }

    public sealed class AiDocumentListItem
    {
        [Required]
        public string DocumentId { get; set; } = string.Empty;

        [Required]
        public string FileName { get; set; } = string.Empty;

        public DateTime UploadedUtc { get; set; }

        public int ChunkCount { get; set; }
    }
}
