using System;

namespace LMS.Master.DTO
{
    public class NotificationOutboxCreateRequestDto
    {
        public string TenantName { get; set; }
        public string StoreCode { get; set; }
        public string OrderNo { get; set; }
        public string NotificationType { get; set; }
        public string IdempotencyKey { get; set; }
    }

    public class NotificationOutboxClaimRequestDto
    {
        public string TenantName { get; set; }
        public string StoreCode { get; set; }
        public long Id { get; set; }
        public int LeaseSeconds { get; set; }
    }

    public class NotificationOutboxStatusRequestDto
    {
        public string TenantName { get; set; }
        public string StoreCode { get; set; }
        public long Id { get; set; }
        public string Status { get; set; }
        public string LastError { get; set; }
        public string ClaimToken { get; set; }
    }

    public class NotificationOutboxDto
    {
        public long Id { get; set; }
        public string TenantName { get; set; }
        public string StoreCode { get; set; }
        public string OrderNo { get; set; }
        public string NotificationType { get; set; }
        public string IdempotencyKey { get; set; }
        public string Status { get; set; }
        public int AttemptCount { get; set; }
        public int MaxAttempts { get; set; }
        public string ClaimToken { get; set; }
        public string LastError { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public DateTime? SentAtUtc { get; set; }
        public DateTime? LockedUntilUtc { get; set; }
    }

    public class NotificationOutboxRecipientDto
    {
        public long Id { get; set; }
        public long NotificationOutboxId { get; set; }
        public string TenantName { get; set; }
        public string StoreCode { get; set; }
        public string RecipientEmail { get; set; }
        public string RecipientKey { get; set; }
        public string RecipientRole { get; set; }
        public string Status { get; set; }
        public int AttemptCount { get; set; }
        public int MaxAttempts { get; set; }
        public string ClaimToken { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public DateTime? SentAtUtc { get; set; }
        public DateTime? LockedUntilUtc { get; set; }
        public string LastError { get; set; }
    }
}
