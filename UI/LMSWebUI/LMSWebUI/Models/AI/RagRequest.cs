using System.ComponentModel.DataAnnotations;

namespace LMSWebUI.Models.AI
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
}
