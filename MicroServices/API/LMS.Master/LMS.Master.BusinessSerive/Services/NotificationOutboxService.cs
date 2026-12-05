using LMS.Master.BusinessSerive.Data;
using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.DTO;
using LMS.Master.DTO.Entity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.Services
{
    public class NotificationOutboxService : INotificationOutboxService
    {
        public const string Pending = "Pending";
        public const string Processing = "Processing";
        public const string Sent = "Sent";
        public const string Failed = "Failed";
        private const int DefaultLeaseSeconds = 300;
        public const int MinimumInspectionLeaseSeconds = 60;
        public const int DefaultMaxAttempts = 3;
        private readonly MasterDbContext _db;

        public NotificationOutboxService(MasterDbContext db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
        }

        public async Task<IReadOnlyList<long>> FindPendingInspectionIdsAsync(string tenantName, string storeCode, int batchSize, CancellationToken cancellationToken = default)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            var take = batchSize <= 0 ? 100 : Math.Min(batchSize, 500);
            return await _db.NotificationOutbox
                .AsNoTracking()
                .Where(x => x.TenantName == tenant
                    && x.StoreCode == store
                    && x.NotificationType == "Inspection"
                    && x.Status == Pending
                    && (x.AttemptCount < x.MaxAttempts || _db.NotificationOutboxRecipients.Any(r => r.NotificationOutboxId == x.Id
                        && r.TenantName == tenant
                        && r.StoreCode == store
                        && r.AttemptCount < r.MaxAttempts
                        && (r.Status == Pending || (r.Status == Processing && r.LockedUntilUtc != null && r.LockedUntilUtc <= DateTime.UtcNow)))))
                .OrderBy(x => x.CreatedAtUtc)
                .ThenBy(x => x.Id)
                .Select(x => x.Id)
                .Take(take)
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<NotificationOutboxDto>> FindPendingInspectionAsync(int batchSize, CancellationToken cancellationToken = default)
        {
            var take = batchSize <= 0 ? 100 : Math.Min(batchSize, 500);
            var now = DateTime.UtcNow;
            var records = await _db.NotificationOutbox
                .AsNoTracking()
                .Where(x => x.NotificationType == "Inspection"
                    && x.Status == Pending
                    && (x.AttemptCount < x.MaxAttempts || _db.NotificationOutboxRecipients.Any(r => r.NotificationOutboxId == x.Id
                        && r.TenantName == x.TenantName
                        && r.StoreCode == x.StoreCode
                        && r.AttemptCount < r.MaxAttempts
                        && (r.Status == Pending || (r.Status == Processing && r.LockedUntilUtc != null && r.LockedUntilUtc <= now)))))
                .OrderBy(x => x.CreatedAtUtc)
                .ThenBy(x => x.Id)
                .Take(take)
                .ToListAsync(cancellationToken);

            return records.Select(ToDto).ToList();
        }

        public async Task<NotificationOutboxDto> ClaimInspectionAsync(string tenantName, string storeCode, long id, int leaseSeconds, CancellationToken cancellationToken = default)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            var normalizedLeaseSeconds = NormalizeInspectionLeaseSeconds(leaseSeconds);
            var now = DateTime.UtcNow;
            var leaseUntil = now.AddSeconds(normalizedLeaseSeconds);
            var claimToken = Guid.NewGuid().ToString("N");
            var updated = await _db.NotificationOutbox
                .Where(x => x.Id == id
                    && x.TenantName == tenant
                    && x.StoreCode == store
                    && x.NotificationType == "Inspection"
                    && (x.AttemptCount < x.MaxAttempts || _db.NotificationOutboxRecipients.Any(r => r.NotificationOutboxId == x.Id
                        && r.TenantName == tenant
                        && r.StoreCode == store
                        && r.AttemptCount < r.MaxAttempts
                        && (r.Status == Pending || (r.Status == Processing && r.LockedUntilUtc != null && r.LockedUntilUtc <= now))))
                    && (x.Status == Pending || (x.Status == Processing && x.LockedUntilUtc != null && x.LockedUntilUtc <= now)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.Status, Processing)
                    .SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1)
                    .SetProperty(x => x.UpdatedAtUtc, now)
                    .SetProperty(x => x.LockedUntilUtc, leaseUntil)
                    .SetProperty(x => x.ClaimToken, claimToken), cancellationToken);

            return updated == 0
                ? null
                : ToDto(await ScopedQuery(tenant, store).FirstAsync(x => x.Id == id && x.ClaimToken == claimToken, cancellationToken));
        }

        public Task<NotificationOutboxDto> RenewInspectionClaimAsync(string tenantName, string storeCode, long id, string claimToken, int leaseSeconds, CancellationToken cancellationToken = default)
            => UpdateInspectionClaimAsync(tenantName, storeCode, id, claimToken, leaseSeconds, cancellationToken);

        public Task<NotificationOutboxDto> MarkInspectionSentAsync(string tenantName, string storeCode, long id, string claimToken, CancellationToken cancellationToken = default)
            => UpdateInspectionStatusAsync(tenantName, storeCode, id, claimToken, Sent, null, cancellationToken);

        public Task<NotificationOutboxDto> MarkInspectionFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, CancellationToken cancellationToken = default)
            => UpdateInspectionStatusAsync(tenantName, storeCode, id, claimToken, null, lastError, cancellationToken);

        public Task<NotificationOutboxDto> MarkInspectionTerminalFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, CancellationToken cancellationToken = default)
            => UpdateInspectionStatusAsync(tenantName, storeCode, id, claimToken, Failed, lastError, cancellationToken);

        private async Task<NotificationOutboxDto> UpdateInspectionClaimAsync(string tenantName, string storeCode, long id, string claimToken, int leaseSeconds, CancellationToken cancellationToken)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            var token = Required(claimToken, nameof(claimToken), 64);
            var normalizedLeaseSeconds = NormalizeInspectionLeaseSeconds(leaseSeconds);
            var now = DateTime.UtcNow;
            var leaseUntil = now.AddSeconds(normalizedLeaseSeconds);
            var updated = await _db.NotificationOutbox
                .Where(x => x.Id == id && x.TenantName == tenant && x.StoreCode == store && x.NotificationType == "Inspection" && x.Status == Processing && x.ClaimToken == token)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.LockedUntilUtc, leaseUntil)
                    .SetProperty(x => x.UpdatedAtUtc, now), cancellationToken);
            return updated == 0 ? null : ToDto(await ScopedQuery(tenant, store).FirstAsync(x => x.Id == id && x.ClaimToken == token, cancellationToken));
        }

        private Task<NotificationOutboxDto> UpdateInspectionStatusAsync(string tenantName, string storeCode, long id, string claimToken, string status, string lastError, CancellationToken cancellationToken)
            => UpdateStatusAsync(tenantName, storeCode, id, claimToken, status, lastError, cancellationToken, "Inspection");

        public async Task<IReadOnlyList<NotificationOutboxRecipientDto>> InitializeInspectionRecipientsAsync(long notificationId, string tenantName, string storeCode, IReadOnlyList<NotificationOutboxRecipientDto> recipients, CancellationToken cancellationToken = default)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            if (!await _db.NotificationOutbox.AnyAsync(x => x.Id == notificationId && x.TenantName == tenant && x.StoreCode == store && x.NotificationType == "Inspection", cancellationToken))
            {
                return Array.Empty<NotificationOutboxRecipientDto>();
            }

            var existing = await RecipientQuery(notificationId, tenant, store).ToListAsync(cancellationToken);
            if (existing.Count == 0 && recipients != null)
            {
                var now = DateTime.UtcNow;
                foreach (var recipient in recipients.Where(x => x != null).GroupBy(x => Required(x.RecipientKey ?? x.RecipientEmail, "recipient", 256), StringComparer.OrdinalIgnoreCase).Select(x => x.First()))
                {
                    _db.NotificationOutboxRecipients.Add(new NotificationOutboxRecipientEntity
                    {
                        NotificationOutboxId = notificationId,
                        TenantName = tenant,
                        StoreCode = store,
                        RecipientEmail = Required(recipient.RecipientEmail, nameof(recipient.RecipientEmail), 256),
                        RecipientKey = Required(recipient.RecipientKey ?? recipient.RecipientEmail, nameof(recipient.RecipientKey), 256).ToLowerInvariant(),
                        RecipientRole = recipient.RecipientRole,
                        Status = Pending,
                        MaxAttempts = recipient.MaxAttempts <= 0 ? DefaultMaxAttempts : recipient.MaxAttempts,
                        CreatedAtUtc = now,
                        UpdatedAtUtc = now
                    });
                }

                try
                {
                    await _db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException ex) when (IsUniqueViolation(ex))
                {
                    foreach (var entry in _db.ChangeTracker.Entries<NotificationOutboxRecipientEntity>().Where(x => x.State == EntityState.Added).ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                }
            }

            return (await RecipientQuery(notificationId, tenant, store).ToListAsync(cancellationToken)).Select(ToDto).ToList();
        }

        public async Task<IReadOnlyList<NotificationOutboxRecipientDto>> GetInspectionRecipientsAsync(long notificationId, string tenantName, string storeCode, CancellationToken cancellationToken = default)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            return (await RecipientQuery(notificationId, tenant, store).OrderBy(x => x.Id).ToListAsync(cancellationToken)).Select(ToDto).ToList();
        }

        public async Task<NotificationOutboxRecipientDto> ClaimInspectionRecipientAsync(long notificationId, string tenantName, string storeCode, long recipientId, int leaseSeconds, CancellationToken cancellationToken = default)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            var normalizedLeaseSeconds = NormalizeInspectionLeaseSeconds(leaseSeconds);
            var now = DateTime.UtcNow;
            var leaseUntil = now.AddSeconds(normalizedLeaseSeconds);
            var token = Guid.NewGuid().ToString("N");
            var updated = await RecipientQuery(notificationId, tenant, store)
                .Where(x => x.Id == recipientId && x.AttemptCount < x.MaxAttempts && (x.Status == Pending || (x.Status == Processing && x.LockedUntilUtc != null && x.LockedUntilUtc <= now)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.Status, Processing)
                    .SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1)
                    .SetProperty(x => x.ClaimToken, token)
                    .SetProperty(x => x.LockedUntilUtc, leaseUntil)
                    .SetProperty(x => x.UpdatedAtUtc, now), cancellationToken);
            return updated == 0 ? null : ToDto(await RecipientQuery(notificationId, tenant, store).AsNoTracking().FirstAsync(x => x.Id == recipientId && x.ClaimToken == token, cancellationToken));
        }

        public Task<NotificationOutboxRecipientDto> RenewInspectionRecipientClaimAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, int leaseSeconds, CancellationToken cancellationToken = default)
            => UpdateRecipientLeaseAsync(notificationId, tenantName, storeCode, recipientId, claimToken, leaseSeconds, cancellationToken);

        public Task<NotificationOutboxRecipientDto> MarkInspectionRecipientSentAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, CancellationToken cancellationToken = default)
            => UpdateRecipientStatusAsync(notificationId, tenantName, storeCode, recipientId, claimToken, Sent, null, cancellationToken);

        public Task<NotificationOutboxRecipientDto> MarkInspectionRecipientFailedAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, string lastError, CancellationToken cancellationToken = default)
            => UpdateRecipientStatusAsync(notificationId, tenantName, storeCode, recipientId, claimToken, null, lastError, cancellationToken);

        private async Task<NotificationOutboxRecipientDto> UpdateRecipientLeaseAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, int leaseSeconds, CancellationToken cancellationToken)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            var normalizedLeaseSeconds = NormalizeInspectionLeaseSeconds(leaseSeconds);
            var now = DateTime.UtcNow;
            var leaseUntil = now.AddSeconds(normalizedLeaseSeconds);
            var updated = await RecipientQuery(notificationId, tenant, store).Where(x => x.Id == recipientId && x.Status == Processing && x.ClaimToken == claimToken)
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.LockedUntilUtc, leaseUntil).SetProperty(x => x.UpdatedAtUtc, now), cancellationToken);
            return updated == 0 ? null : ToDto(await RecipientQuery(notificationId, tenant, store).FirstAsync(x => x.Id == recipientId && x.ClaimToken == claimToken, cancellationToken));
        }

        private async Task<NotificationOutboxRecipientDto> UpdateRecipientStatusAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, string status, string lastError, CancellationToken cancellationToken)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            var now = DateTime.UtcNow;
            var updated = await RecipientQuery(notificationId, tenant, store).Where(x => x.Id == recipientId && x.Status == Processing && x.ClaimToken == claimToken)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.Status, x => status ?? (x.AttemptCount < x.MaxAttempts ? Pending : Failed))
                    .SetProperty(x => x.LastError, lastError)
                    .SetProperty(x => x.UpdatedAtUtc, now)
                    .SetProperty(x => x.LockedUntilUtc, (DateTime?)null)
                    .SetProperty(x => x.ClaimToken, (string)null)
                    .SetProperty(x => x.SentAtUtc, status == Sent ? now : (DateTime?)null), cancellationToken);
            return updated == 0 ? null : ToDto(await RecipientQuery(notificationId, tenant, store).FirstAsync(x => x.Id == recipientId, cancellationToken));
        }

        private static int NormalizeInspectionLeaseSeconds(int leaseSeconds)
        {
            if (leaseSeconds <= 0) return DefaultLeaseSeconds;
            if (leaseSeconds < MinimumInspectionLeaseSeconds)
            {
                throw new ArgumentOutOfRangeException(nameof(leaseSeconds), leaseSeconds, $"Inspection leases must be at least {MinimumInspectionLeaseSeconds} seconds to cover the SMTP timeout.");
            }

            return Math.Min(leaseSeconds, 3600);
        }

        public async Task<NotificationOutboxDto> CreateOrGetAsync(string tenantName, string storeCode, NotificationOutboxCreateRequestDto request, CancellationToken cancellationToken = default)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            var order = Required(request?.OrderNo, nameof(request.OrderNo), 64);
            var type = Required(request?.NotificationType, nameof(request.NotificationType), 64);
            var key = Required(request?.IdempotencyKey, nameof(request.IdempotencyKey), 256);

            var existing = await ScopedQuery(tenant, store)
                .FirstOrDefaultAsync(x => x.OrderNo == order && x.NotificationType == type, cancellationToken);
            if (existing != null)
            {
                return ToDto(existing);
            }

            var now = DateTime.UtcNow;
            var entity = new NotificationOutboxEntity
            {
                TenantName = tenant,
                StoreCode = store,
                OrderNo = order,
                NotificationType = type,
                IdempotencyKey = key,
                Status = Pending,
                AttemptCount = 0,
                MaxAttempts = DefaultMaxAttempts,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            _db.NotificationOutbox.Add(entity);
            try
            {
                await _db.SaveChangesAsync(cancellationToken);
                return ToDto(entity);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                _db.Entry(entity).State = EntityState.Detached;
                var concurrent = await ScopedQuery(tenant, store)
                    .FirstAsync(x => x.OrderNo == order && x.NotificationType == type, cancellationToken);
                return ToDto(concurrent);
            }
        }

        public async Task<NotificationOutboxDto> ClaimAsync(string tenantName, string storeCode, long id, int leaseSeconds, CancellationToken cancellationToken = default)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            var now = DateTime.UtcNow;
            var leaseUntil = now.AddSeconds(leaseSeconds <= 0 ? DefaultLeaseSeconds : Math.Min(leaseSeconds, 3600));
            var claimToken = Guid.NewGuid().ToString("N");

            var updated = await _db.NotificationOutbox
                .Where(x => x.Id == id && x.TenantName == tenant && x.StoreCode == store
                    && x.AttemptCount < x.MaxAttempts
                    && (x.Status == Pending || (x.Status == Processing && x.LockedUntilUtc != null && x.LockedUntilUtc <= now)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.Status, Processing)
                    .SetProperty(x => x.AttemptCount, x => x.AttemptCount + 1)
                    .SetProperty(x => x.UpdatedAtUtc, now)
                    .SetProperty(x => x.LockedUntilUtc, leaseUntil)
                    .SetProperty(x => x.ClaimToken, claimToken), cancellationToken);

            if (updated == 0)
            {
                return null;
            }

            return ToDto(await ScopedQuery(tenant, store).FirstAsync(x => x.Id == id && x.ClaimToken == claimToken, cancellationToken));
        }

        public Task<NotificationOutboxDto> MarkSentAsync(string tenantName, string storeCode, long id, string claimToken, CancellationToken cancellationToken = default)
            => UpdateStatusAsync(tenantName, storeCode, id, claimToken, Sent, null, cancellationToken);

        public Task<NotificationOutboxDto> MarkFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, CancellationToken cancellationToken = default)
            => UpdateStatusAsync(tenantName, storeCode, id, claimToken, null, lastError, cancellationToken);

        private async Task<NotificationOutboxDto> UpdateStatusAsync(string tenantName, string storeCode, long id, string claimToken, string status, string lastError, CancellationToken cancellationToken, string notificationType = null)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            var now = DateTime.UtcNow;
            var updated = await _db.NotificationOutbox
                .Where(x => x.Id == id && x.TenantName == tenant && x.StoreCode == store && x.Status == Processing && x.ClaimToken == claimToken && (notificationType == null || x.NotificationType == notificationType))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.Status, x => status ?? (x.AttemptCount < x.MaxAttempts
                        || (notificationType == "Inspection" && _db.NotificationOutboxRecipients.Any(r => r.NotificationOutboxId == x.Id
                            && r.AttemptCount < r.MaxAttempts
                            && (r.Status == Pending || (r.Status == Processing && r.LockedUntilUtc != null && r.LockedUntilUtc <= now))))
                        ? Pending : Failed))
                    .SetProperty(x => x.LastError, lastError)
                    .SetProperty(x => x.UpdatedAtUtc, now)
                    .SetProperty(x => x.LockedUntilUtc, (DateTime?)null)
                    .SetProperty(x => x.ClaimToken, (string)null)
                    .SetProperty(x => x.SentAtUtc, status == Sent ? now : (DateTime?)null), cancellationToken);

            return updated == 0
                ? null
                : ToDto(await ScopedQuery(tenant, store).FirstAsync(x => x.Id == id, cancellationToken));
        }

        private IQueryable<NotificationOutboxEntity> ScopedQuery(string tenant, string store)
            => _db.NotificationOutbox.Where(x => x.TenantName == tenant && x.StoreCode == store);

        private IQueryable<NotificationOutboxRecipientEntity> RecipientQuery(long notificationId, string tenant, string store)
            => _db.NotificationOutboxRecipients.Where(x => x.NotificationOutboxId == notificationId && x.TenantName == tenant && x.StoreCode == store);

        private static NotificationOutboxDto ToDto(NotificationOutboxEntity entity) => new NotificationOutboxDto
        {
            Id = entity.Id,
            TenantName = entity.TenantName,
            StoreCode = entity.StoreCode,
            OrderNo = entity.OrderNo,
            NotificationType = entity.NotificationType,
            IdempotencyKey = entity.IdempotencyKey,
            Status = entity.Status,
            AttemptCount = entity.AttemptCount,
            MaxAttempts = entity.MaxAttempts,
            ClaimToken = entity.ClaimToken,
            LastError = entity.LastError,
            CreatedAtUtc = entity.CreatedAtUtc,
            UpdatedAtUtc = entity.UpdatedAtUtc,
            SentAtUtc = entity.SentAtUtc,
            LockedUntilUtc = entity.LockedUntilUtc
        };

        private static NotificationOutboxRecipientDto ToDto(NotificationOutboxRecipientEntity entity) => new NotificationOutboxRecipientDto
        {
            Id = entity.Id,
            NotificationOutboxId = entity.NotificationOutboxId,
            TenantName = entity.TenantName,
            StoreCode = entity.StoreCode,
            RecipientEmail = entity.RecipientEmail,
            RecipientKey = entity.RecipientKey,
            RecipientRole = entity.RecipientRole,
            Status = entity.Status,
            AttemptCount = entity.AttemptCount,
            MaxAttempts = entity.MaxAttempts,
            ClaimToken = entity.ClaimToken,
            CreatedAtUtc = entity.CreatedAtUtc,
            UpdatedAtUtc = entity.UpdatedAtUtc,
            SentAtUtc = entity.SentAtUtc,
            LockedUntilUtc = entity.LockedUntilUtc,
            LastError = entity.LastError
        };

        private static string Required(string value, string name, int maxLength)
        {
            var result = value?.Trim();
            if (string.IsNullOrWhiteSpace(result) || result.Length > maxLength)
            {
                throw new ArgumentException($"{name} is required and cannot exceed {maxLength} characters.", name);
            }

            return result;
        }

        private static bool IsUniqueViolation(DbUpdateException exception)
            => exception.InnerException is SqlException sqlException
                && (sqlException.Number == 2601 || sqlException.Number == 2627);
    }
}
