using LMS.Master.BusinessSerive.Data;
using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.DTO;
using LMS.Master.DTO.Entity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System;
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
        public const int DefaultMaxAttempts = 3;
        private readonly MasterDbContext _db;

        public NotificationOutboxService(MasterDbContext db)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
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

        private async Task<NotificationOutboxDto> UpdateStatusAsync(string tenantName, string storeCode, long id, string claimToken, string status, string lastError, CancellationToken cancellationToken)
        {
            var tenant = Required(tenantName, nameof(tenantName), 256);
            var store = Required(storeCode, nameof(storeCode), 64);
            var now = DateTime.UtcNow;
            var updated = await _db.NotificationOutbox
                .Where(x => x.Id == id && x.TenantName == tenant && x.StoreCode == store && x.Status == Processing && x.ClaimToken == claimToken)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.Status, x => status ?? (x.AttemptCount < x.MaxAttempts ? Pending : Failed))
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
