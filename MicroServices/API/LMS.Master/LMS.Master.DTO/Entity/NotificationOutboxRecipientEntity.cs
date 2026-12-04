using System;
using System.ComponentModel.DataAnnotations;

namespace LMS.Master.DTO.Entity
{
    public class NotificationOutboxRecipientEntity
    {
        [Key]
        public long Id { get; set; }

        [Required]
        public long NotificationOutboxId { get; set; }

        [Required]
        [MaxLength(256)]
        public string TenantName { get; set; }

        [Required]
        [MaxLength(64)]
        public string StoreCode { get; set; }

        [Required]
        [MaxLength(256)]
        public string RecipientEmail { get; set; }

        [Required]
        [MaxLength(256)]
        public string RecipientKey { get; set; }

        [MaxLength(64)]
        public string RecipientRole { get; set; }

        [Required]
        [MaxLength(16)]
        public string Status { get; set; }

        public int AttemptCount { get; set; }
        public int MaxAttempts { get; set; }

        [MaxLength(64)]
        public string ClaimToken { get; set; }

        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public DateTime? SentAtUtc { get; set; }
        public DateTime? LockedUntilUtc { get; set; }

        [MaxLength(2000)]
        public string LastError { get; set; }
    }
}
