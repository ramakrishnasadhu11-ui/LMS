using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace LMS.Master.DTO.AI
{
    public sealed class RagRequest
    {
        [Required(ErrorMessage = "Question is required.")]
        [StringLength(
            4000,
            MinimumLength = 3,
            ErrorMessage = "Question must contain between 3 and 4000 characters.")]
        public string Question { get; set; } = string.Empty;
    }

    public sealed class RagResponse
    {
        [Required]
        public string Answer { get; set; } = string.Empty;

        public IReadOnlyList<RagResponseSource> Sources { get; set; } = Array.Empty<RagResponseSource>();
    }

    public sealed class RagResponseSource
    {
        [Required]
        public string DocumentId { get; set; } = string.Empty;

        [Required]
        public string FileName { get; set; } = string.Empty;

        public int ChunkSequence { get; set; }

        [Range(-1, 1)]
        public double Similarity { get; set; }
    }
}
