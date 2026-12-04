using LMS.Master.DTO.Entity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.WebApi.Tests
{
    internal sealed class CreateLaundryOrderOutboxFailureInterceptor : SaveChangesInterceptor
    {
        private bool _hasThrown;

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            TryThrow(eventData?.Context);
            return base.SavingChanges(eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            TryThrow(eventData?.Context);
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        private void TryThrow(DbContext context)
        {
            if (_hasThrown || context == null)
            {
                return;
            }

            if (!context.ChangeTracker.Entries<NotificationOutboxEntity>()
                .Any(entry => entry.State == EntityState.Added))
            {
                return;
            }

            _hasThrown = true;
            throw new InvalidOperationException("TEST_INJECTED_NOTIFICATION_OUTBOX_PERSISTENCE_FAILURE");
        }
    }
}
