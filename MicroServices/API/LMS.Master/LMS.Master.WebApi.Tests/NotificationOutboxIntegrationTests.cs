using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.Data;
using LMS.Master.BusinessSerive.Services;
using LMS.Master.DTO;
using LMS.Master.DTO.Entity;
using LMS.Master.WebApi.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Sdk;

namespace LMS.Master.WebApi.Tests
{
    public class NotificationOutboxIntegrationTests : IClassFixture<NotificationOutboxSqlServerFixture>
    {
        private readonly NotificationOutboxSqlServerFixture _fixture;

        public NotificationOutboxIntegrationTests(NotificationOutboxSqlServerFixture fixture) => _fixture = fixture;

        [Fact]
        public async Task UniqueIndex_PreventsDuplicateNotifications()
        {
            EnsureReady();
            await using var db = _fixture.CreateDbContext();
            db.NotificationOutbox.AddRange(Entity("tenant-a", "store-a", "order-1", "Inspection"), Entity("tenant-a", "store-a", "order-1", "Inspection"));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        [Fact]
        public async Task InspectionDiscovery_ExcludesNonInspectionAndNonPendingRows()
        {
            EnsureReady();
            await using (var db = _fixture.CreateDbContext())
            {
                db.NotificationOutbox.AddRange(
                    Entity("tenant-phase2b1-discovery", "store-i", "inspection", "Inspection"),
                    Entity("tenant-phase2b1-discovery", "store-i", "invoice", "Invoice"));
                await db.SaveChangesAsync();
                var invoice = await db.NotificationOutbox.SingleAsync(x => x.TenantName == "tenant-phase2b1-discovery" && x.OrderNo == "invoice");
                invoice.Status = NotificationOutboxService.Sent;
                await db.SaveChangesAsync();
            }

            await using var verify = _fixture.CreateDbContext();
            var ids = await new NotificationOutboxService(verify).FindPendingInspectionIdsAsync("tenant-phase2b1-discovery", "store-i", 10);
            Assert.Single(ids);
            Assert.Equal("inspection", (await verify.NotificationOutbox.FindAsync(ids[0])).OrderNo);
        }

        [Fact]
        public async Task InspectionDiscovery_FindsPendingRecordsAcrossTenantsAndStores()
        {
            EnsureReady();
            await using (var db = _fixture.CreateDbContext())
            {
                db.NotificationOutbox.AddRange(
                    Entity("tenant-global-a", "store-a", "order-a", "Inspection"),
                    Entity("tenant-global-b", "store-b", "order-b", "Inspection"),
                    Entity("tenant-global-a", "store-a", "order-invoice", "Invoice"));
                await db.SaveChangesAsync();

                var exhausted = Entity("tenant-global-c", "store-c", "order-exhausted", "Inspection");
                exhausted.AttemptCount = exhausted.MaxAttempts;
                db.NotificationOutbox.Add(exhausted);
                await db.SaveChangesAsync();
            }

            await using var verify = _fixture.CreateDbContext();
            var records = await new NotificationOutboxService(verify).FindPendingInspectionAsync(20);

            Assert.Contains(records, x => x.TenantName == "tenant-global-a" && x.StoreCode == "store-a" && x.OrderNo == "order-a");
            Assert.Contains(records, x => x.TenantName == "tenant-global-b" && x.StoreCode == "store-b" && x.OrderNo == "order-b");
            Assert.DoesNotContain(records, x => x.OrderNo == "order-invoice" || x.OrderNo == "order-exhausted");
        }

        [Fact]
        public async Task InspectionClaim_ExcludesNonInspectionAndAllowsOnlyOneConcurrentWorker()
        {
            EnsureReady();
            var inspection = await CreateAsync("tenant-phase2b1-claim", "store-j", "inspection");
            await using (var db = _fixture.CreateDbContext())
            {
                db.NotificationOutbox.Add(Entity("tenant-phase2b1-claim", "store-j", "invoice", "Invoice"));
                await db.SaveChangesAsync();
            }

            var claims = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            {
                await using var db = _fixture.CreateDbContext();
                return await new NotificationOutboxService(db).ClaimInspectionAsync("tenant-phase2b1-claim", "store-j", inspection.Id, 300);
            }));
            var results = await Task.WhenAll(claims);
            Assert.Single(results.Where(x => x != null));

            await using var invoiceDb = _fixture.CreateDbContext();
            var invoice = await invoiceDb.NotificationOutbox.SingleAsync(x => x.TenantName == "tenant-phase2b1-claim" && x.OrderNo == "invoice");
            Assert.Null(await new NotificationOutboxService(invoiceDb).ClaimInspectionAsync("tenant-phase2b1-claim", "store-j", invoice.Id, 300));
        }

        [Fact]
        public async Task InspectionClaim_ExpiredLeaseCanBeRecoveredAndOldTokenCannotUpdate()
        {
            EnsureReady();
            var created = await CreateAsync("tenant-phase2b1-expiry", "store-k", "inspection");
            var first = await ClaimInspectionAsync("tenant-phase2b1-expiry", "store-k", created.Id, 300);
            await using (var db = _fixture.CreateDbContext())
            {
                var entity = await db.NotificationOutbox.SingleAsync(x => x.Id == created.Id);
                entity.LockedUntilUtc = DateTime.UtcNow.AddSeconds(-1);
                await db.SaveChangesAsync();
            }

            var second = await ClaimInspectionAsync("tenant-phase2b1-expiry", "store-k", created.Id, 300);
            Assert.NotNull(second);
            Assert.NotEqual(first.ClaimToken, second.ClaimToken);
            await using var verify = _fixture.CreateDbContext();
            var service = new NotificationOutboxService(verify);
            Assert.Null(await service.MarkInspectionSentAsync("tenant-phase2b1-expiry", "store-k", created.Id, first.ClaimToken));
            Assert.NotNull(await service.RenewInspectionClaimAsync("tenant-phase2b1-expiry", "store-k", created.Id, second.ClaimToken, 300));
            Assert.NotNull(await service.MarkInspectionSentAsync("tenant-phase2b1-expiry", "store-k", created.Id, second.ClaimToken));
        }

        [Fact]
        public async Task InspectionRecipients_InitializeIdempotentlyAndPreserveSnapshot()
        {
            EnsureReady();
            var notification = await CreateAsync("tenant-phase2b3-recipients", "store-r", "order-r");
            await using var db = _fixture.CreateDbContext();
            var service = new NotificationOutboxService(db);
            var first = await service.InitializeInspectionRecipientsAsync(notification.Id, notification.TenantName, notification.StoreCode, new[]
            {
                Recipient("admin@example.test", "StoreAdminEmail"),
                Recipient("ADMIN@example.test", "StoreManagerEmail"),
                Recipient("processing@example.test", "ProcessingTeamEmail")
            });
            var second = await service.InitializeInspectionRecipientsAsync(notification.Id, notification.TenantName, notification.StoreCode, new[]
            {
                Recipient("replacement@example.test", "StoreAdminEmail")
            });

            Assert.Equal(2, first.Count);
            Assert.Equal(2, second.Count);
            Assert.DoesNotContain(second, x => x.RecipientEmail == "replacement@example.test");
        }

        [Fact]
        public async Task InspectionRecipients_ConcurrentClaimsAllowOnlyOneOwner()
        {
            EnsureReady();
            var notification = await CreateAsync("tenant-phase2b3-concurrency", "store-r", "order-c");
            await using (var db = _fixture.CreateDbContext())
            {
                await new NotificationOutboxService(db).InitializeInspectionRecipientsAsync(notification.Id, notification.TenantName, notification.StoreCode, new[] { Recipient("claim@example.test", null) });
            }

            await using var read = _fixture.CreateDbContext();
            var recipient = await read.NotificationOutboxRecipients.SingleAsync(x => x.NotificationOutboxId == notification.Id);
            var claims = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            {
                await using var db = _fixture.CreateDbContext();
                return await new NotificationOutboxService(db).ClaimInspectionRecipientAsync(notification.Id, notification.TenantName, notification.StoreCode, recipient.Id, 300);
            }));
            var results = await Task.WhenAll(claims);

            Assert.Single(results.Where(x => x != null));
        }

        [Fact]
        public async Task InspectionRecipientClaim_ReturnsFreshTokenAndLeaseAfterTrackedRecipientLoad()
        {
            EnsureReady();
            var notification = await CreateAsync("tenant-phase2b3-refresh", "store-r", "order-refresh");
            await using var db = _fixture.CreateDbContext();
            var service = new NotificationOutboxService(db);

            await service.InitializeInspectionRecipientsAsync(notification.Id, notification.TenantName, notification.StoreCode, new[] { Recipient("refresh@example.test", null) });
            var trackedRecipient = await db.NotificationOutboxRecipients.SingleAsync(x => x.NotificationOutboxId == notification.Id);

            var claimed = await service.ClaimInspectionRecipientAsync(notification.Id, notification.TenantName, notification.StoreCode, trackedRecipient.Id, 300);

            Assert.NotNull(claimed);
            Assert.False(string.IsNullOrWhiteSpace(claimed.ClaimToken));
            Assert.True(claimed.LockedUntilUtc > DateTime.UtcNow);
            Assert.Equal("Processing", claimed.Status);
            Assert.Equal(1, claimed.AttemptCount);
        }

        [Fact]
        public async Task InspectionRecipients_ExpiredLeaseRecoversAndRejectsStaleToken()
        {
            EnsureReady();
            var notification = await CreateAsync("tenant-phase2b3-lease", "store-r", "order-l");
            await using (var db = _fixture.CreateDbContext())
            {
                var service = new NotificationOutboxService(db);
                await service.InitializeInspectionRecipientsAsync(notification.Id, notification.TenantName, notification.StoreCode, new[] { Recipient("lease@example.test", null) });
            }

            NotificationOutboxRecipientDto first;
            await using (var db = _fixture.CreateDbContext())
            {
                var recipient = await db.NotificationOutboxRecipients.SingleAsync(x => x.NotificationOutboxId == notification.Id);
                first = await new NotificationOutboxService(db).ClaimInspectionRecipientAsync(notification.Id, notification.TenantName, notification.StoreCode, recipient.Id, 300);
                recipient.LockedUntilUtc = DateTime.UtcNow.AddSeconds(-1);
                await db.SaveChangesAsync();
            }

            NotificationOutboxRecipientDto second;
            await using (var db = _fixture.CreateDbContext())
            {
                second = await new NotificationOutboxService(db).ClaimInspectionRecipientAsync(notification.Id, notification.TenantName, notification.StoreCode, first.Id, 300);
                var service = new NotificationOutboxService(db);
                Assert.Null(await service.MarkInspectionRecipientSentAsync(notification.Id, notification.TenantName, notification.StoreCode, first.Id, first.ClaimToken));
                Assert.NotNull(await service.RenewInspectionRecipientClaimAsync(notification.Id, notification.TenantName, notification.StoreCode, second.Id, second.ClaimToken, 300));
            }

            Assert.NotEqual(first.ClaimToken, second.ClaimToken);
        }

        [Fact]
        public async Task InspectionClaim_AllowsEligibleRecipientRetryAfterParentAttemptsExhausted()
        {
            EnsureReady();
            var notification = await CreateAsync("tenant-phase2b31-parent", "store-r", "order-p");
            await using (var db = _fixture.CreateDbContext())
            {
                var entity = await db.NotificationOutbox.SingleAsync(x => x.Id == notification.Id);
                entity.AttemptCount = entity.MaxAttempts;
                await db.SaveChangesAsync();
                await new NotificationOutboxService(db).InitializeInspectionRecipientsAsync(notification.Id, notification.TenantName, notification.StoreCode, new[] { Recipient("retry@example.test", null) });
            }

            await using var verify = _fixture.CreateDbContext();
            var claimed = await new NotificationOutboxService(verify).ClaimInspectionAsync(notification.TenantName, notification.StoreCode, notification.Id, 300);
            Assert.NotNull(claimed);
        }

        [Fact]
        public void RecipientModel_HasRestrictiveParentForeignKeyAndExpectedIndexes()
        {
            using var db = _fixture.CreateDbContext();
            var entity = db.Model.FindEntityType(typeof(NotificationOutboxRecipientEntity));
            var foreignKey = Assert.Single(entity.GetForeignKeys());

            Assert.Equal(typeof(NotificationOutboxEntity), foreignKey.PrincipalEntityType.ClrType);
            Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
            Assert.Contains(entity.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(new[] { "NotificationOutboxId", "RecipientKey" }));
            Assert.Contains(entity.GetIndexes(), x => x.Properties.Select(p => p.Name).SequenceEqual(new[] { "NotificationOutboxId", "Status" }));
            Assert.Contains(entity.GetIndexes(), x => x.Properties.Select(p => p.Name).SequenceEqual(new[] { "TenantName", "StoreCode", "Status", "LockedUntilUtc" }));
        }

        [Fact]
        public async Task InspectionDiscovery_RediscoverParentWithRetryableRecipientAfterParentAttemptsExhausted()
        {
            EnsureReady();
            var notification = await CreateAsync("tenant-phase2b41-rediscovery", "store-r", "order-r");
            await using (var db = _fixture.CreateDbContext())
            {
                var service = new NotificationOutboxService(db);
                var entity = await db.NotificationOutbox.SingleAsync(x => x.Id == notification.Id);
                entity.AttemptCount = entity.MaxAttempts;
                await db.SaveChangesAsync();
                await service.InitializeInspectionRecipientsAsync(notification.Id, notification.TenantName, notification.StoreCode, new[] { Recipient("rediscover@example.test", null) });
            }

            await using var verify = _fixture.CreateDbContext();
            var ids = await new NotificationOutboxService(verify).FindPendingInspectionIdsAsync(notification.TenantName, notification.StoreCode, 10);

            Assert.Contains(notification.Id, ids);
        }

        private static NotificationOutboxRecipientDto Recipient(string email, string role) => new NotificationOutboxRecipientDto
        {
            RecipientEmail = email,
            RecipientKey = email.Trim().ToLowerInvariant(),
            RecipientRole = role,
            MaxAttempts = NotificationOutboxService.DefaultMaxAttempts
        };

        [Fact]
        public async Task ConcurrentCreateOrGet_ReturnsSameRecordAndCreatesOneRow()
        {
            EnsureReady();
            var requests = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            {
                await using var db = _fixture.CreateDbContext();
                return await new NotificationOutboxService(db).CreateOrGetAsync("tenant-b", "store-b", Request("order-2", "Inspection"));
            }));
            var results = await Task.WhenAll(requests);
            Assert.Single(results.Select(x => x.Id).Distinct());
            await using var verify = _fixture.CreateDbContext();
            Assert.Equal(1, await verify.NotificationOutbox.CountAsync(x => x.TenantName == "tenant-b" && x.StoreCode == "store-b" && x.OrderNo == "order-2"));
        }

        private async Task<NotificationOutboxDto> ClaimInspectionAsync(string tenant, string store, long id, int leaseSeconds)
        {
            await using var db = _fixture.CreateDbContext();
            return await new NotificationOutboxService(db).ClaimInspectionAsync(tenant, store, id, leaseSeconds);
        }

        [Fact]
        public async Task ConcurrentClaim_AllowsOnlyOneWorker()
        {
            EnsureReady();
            var created = await CreateAsync("tenant-c", "store-c", "order-3");
            var claims = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
            {
                await using var db = _fixture.CreateDbContext();
                return await new NotificationOutboxService(db).ClaimAsync("tenant-c", "store-c", created.Id, 300);
            }));
            var results = await Task.WhenAll(claims);
            Assert.Single(results.Where(x => x != null));
            Assert.NotNull(results.Single(x => x != null).ClaimToken);
        }

        [Fact]
        public async Task ExpiredLease_CanBeReclaimed_ButActiveLeaseCannot()
        {
            EnsureReady();
            var created = await CreateAsync("tenant-d", "store-d", "order-4");
            var first = await ClaimAsync("tenant-d", "store-d", created.Id, 300);
            Assert.Null(await ClaimAsync("tenant-d", "store-d", created.Id, 300));
            await using (var db = _fixture.CreateDbContext())
            {
                var entity = await db.NotificationOutbox.SingleAsync(x => x.Id == created.Id);
                entity.LockedUntilUtc = DateTime.UtcNow.AddSeconds(-1);
                await db.SaveChangesAsync();
            }
            var reclaimed = await ClaimAsync("tenant-d", "store-d", created.Id, 300);
            Assert.NotNull(reclaimed);
            Assert.NotEqual(first.ClaimToken, reclaimed.ClaimToken);
        }

        [Fact]
        public async Task SentNotification_CannotBeClaimedAgain()
        {
            EnsureReady();
            var created = await CreateAsync("tenant-e", "store-e", "order-5");
            var claim = await ClaimAsync("tenant-e", "store-e", created.Id, 300);
            await using var db = _fixture.CreateDbContext();
            Assert.NotNull(await new NotificationOutboxService(db).MarkSentAsync("tenant-e", "store-e", created.Id, claim.ClaimToken));
            Assert.Null(await new NotificationOutboxService(db).ClaimAsync("tenant-e", "store-e", created.Id, 300));
        }

        [Fact]
        public async Task StatusTransitions_RequireCurrentClaimOwner()
        {
            EnsureReady();
            var created = await CreateAsync("tenant-f", "store-f", "order-6");
            await using var db = _fixture.CreateDbContext();
            var service = new NotificationOutboxService(db);
            Assert.Null(await service.MarkSentAsync("tenant-f", "store-f", created.Id, "invalid"));
            var claim = await service.ClaimAsync("tenant-f", "store-f", created.Id, 300);
            Assert.Null(await service.MarkFailedAsync("tenant-f", "store-f", created.Id, "invalid", "stale"));
            Assert.NotNull(await service.MarkFailedAsync("tenant-f", "store-f", created.Id, claim.ClaimToken, "failed"));
        }

        [Fact]
        public async Task FailedNotification_IsRetriedUntilMaximumAttempts()
        {
            EnsureReady();
            var created = await CreateAsync("tenant-g", "store-g", "order-7");
            for (var attempt = 1; attempt <= NotificationOutboxService.DefaultMaxAttempts; attempt++)
            {
                var claim = await ClaimAsync("tenant-g", "store-g", created.Id, 300);
                Assert.NotNull(claim);
                await using var db = _fixture.CreateDbContext();
                var failed = await new NotificationOutboxService(db).MarkFailedAsync("tenant-g", "store-g", created.Id, claim.ClaimToken, $"attempt-{attempt}");
                Assert.NotNull(failed);
                Assert.Equal(attempt < NotificationOutboxService.DefaultMaxAttempts
                    ? NotificationOutboxService.Pending
                    : NotificationOutboxService.Failed, failed.Status);
                Assert.Equal($"attempt-{attempt}", failed.LastError);
                Assert.Null(failed.ClaimToken);
                Assert.Null(failed.LockedUntilUtc);
            }
            Assert.Null(await ClaimAsync("tenant-g", "store-g", created.Id, 300));
            await using var verify = _fixture.CreateDbContext();
            var entity = await verify.NotificationOutbox.SingleAsync(x => x.Id == created.Id);
            Assert.Equal(NotificationOutboxService.DefaultMaxAttempts, entity.AttemptCount);
            Assert.Equal(NotificationOutboxService.Failed, entity.Status);
            Assert.Equal("attempt-3", entity.LastError);
            Assert.Null(entity.ClaimToken);
            Assert.Null(entity.LockedUntilUtc);
        }

        [Fact]
        public async Task SameOrderNumber_DifferentScopesRemainIsolated()
        {
            EnsureReady();
            var one = await CreateAsync("tenant-h", "store-1", "same-order");
            var two = await CreateAsync("tenant-h", "store-2", "same-order");
            var three = await CreateAsync("tenant-i", "store-1", "same-order");
            Assert.NotEqual(one.Id, two.Id);
            Assert.NotEqual(one.Id, three.Id);
        }

        [Fact]
        public async Task Controller_RejectsManipulatedTenantAndStoreScope()
        {
            var service = new StubOutboxService();
            var controller = new NotificationOutboxController(service)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                        {
                            new Claim("tenantName", "tenant-auth"),
                            new Claim("storeCode", "store-auth")
                        }, "test"))
                    }
                }
            };
            var manipulated = Request("order-8", "Inspection");
            manipulated.TenantName = "tenant-other";
            manipulated.StoreCode = "store-other";
            var result = await controller.CreateOrGet(manipulated);
            Assert.IsType<BadRequestObjectResult>(result.Result);
        }

        [Theory]
        [InlineData("StoreUser")]
        [InlineData("TenantAdmin")]
        [InlineData("StoreAdmin")]
        [InlineData("Admin")]
        [InlineData("SuperAdmin")]
        public async Task Controller_AllSupportedRolesCanUseAuthorizedScope(string role)
        {
            var service = new StubOutboxService();
            var controller = CreateController(service, role, "tenant-auth", "S1,S2");
            var request = Request("order-authorized", "Inspection");
            request.TenantName = "tenant-auth";
            request.StoreCode = "S2";

            var result = await controller.CreateOrGet(request);

            Assert.IsType<OkObjectResult>(result.Result);
        }

        [Fact]
        public async Task Controller_RejectsMissingTenantIdentity()
        {
            var controller = CreateController(new StubOutboxService(), "StoreUser", null, "S1");
            var request = Request("order-missing-tenant", "Inspection");
            request.TenantName = "tenant-requested";
            request.StoreCode = "S1";

            var result = await controller.CreateOrGet(request);

            Assert.IsType<BadRequestObjectResult>(result.Result);
        }

        [Fact]
        public async Task Controller_RejectsMissingStoreMembership()
        {
            var controller = CreateController(new StubOutboxService(), "StoreUser", "tenant-auth", null);
            var request = Request("order-missing-store", "Inspection");
            request.TenantName = "tenant-auth";
            request.StoreCode = "S1";

            var result = await controller.CreateOrGet(request);

            Assert.IsType<BadRequestObjectResult>(result.Result);
        }

        [Fact]
        public async Task Controller_RejectsUnauthorizedStore()
        {
            var controller = CreateController(new StubOutboxService(), "StoreUser", "tenant-auth", "S1,S2");
            var request = Request("order-unauthorized-store", "Inspection");
            request.TenantName = "tenant-auth";
            request.StoreCode = "S3";

            var result = await controller.CreateOrGet(request);

            Assert.IsType<BadRequestObjectResult>(result.Result);
        }

        [Fact]
        public async Task Controller_RejectsTenantHeaderMismatch()
        {
            var controller = CreateController(new StubOutboxService(), "TenantAdmin", "tenant-auth", "S1");
            controller.HttpContext.Request.Headers["X-TenantName"] = "tenant-other";
            var request = Request("order-tenant-header", "Inspection");
            request.TenantName = "tenant-auth";
            request.StoreCode = "S1";

            var result = await controller.CreateOrGet(request);

            Assert.IsType<BadRequestObjectResult>(result.Result);
        }

        [Fact]
        public async Task Controller_RejectsStoreHeaderMismatch()
        {
            var controller = CreateController(new StubOutboxService(), "StoreAdmin", "tenant-auth", "S1,S2");
            controller.HttpContext.Request.Headers["X-StoreCode"] = "S3";
            var request = Request("order-store-header", "Inspection");
            request.TenantName = "tenant-auth";
            request.StoreCode = "S1";

            var result = await controller.CreateOrGet(request);

            Assert.IsType<BadRequestObjectResult>(result.Result);
        }

        private async Task<NotificationOutboxDto> CreateAsync(string tenant, string store, string order)
        {
            await using var db = _fixture.CreateDbContext();
            return await new NotificationOutboxService(db).CreateOrGetAsync(tenant, store, Request(order, "Inspection"));
        }

        private async Task<NotificationOutboxDto> ClaimAsync(string tenant, string store, long id, int leaseSeconds)
        {
            await using var db = _fixture.CreateDbContext();
            return await new NotificationOutboxService(db).ClaimAsync(tenant, store, id, leaseSeconds);
        }

        private static NotificationOutboxCreateRequestDto Request(string order, string type) => new NotificationOutboxCreateRequestDto
        {
            OrderNo = order,
            NotificationType = type,
            IdempotencyKey = $"key-{order}"
        };

        private static NotificationOutboxController CreateController(
            StubOutboxService service,
            string role,
            string tenantName,
            string storeCodes)
        {
            var claims = new List<Claim>();
            if (!string.IsNullOrWhiteSpace(role))
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }

            if (!string.IsNullOrWhiteSpace(tenantName))
            {
                claims.Add(new Claim("tenantName", tenantName));
            }

            if (!string.IsNullOrWhiteSpace(storeCodes))
            {
                claims.Add(new Claim("storeCodes", storeCodes));
            }

            var context = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(claims, "testAuth"))
            };

            return new NotificationOutboxController(service)
            {
                ControllerContext = new ControllerContext { HttpContext = context }
            };
        }

        private static NotificationOutboxEntity Entity(string tenant, string store, string order, string type) => new NotificationOutboxEntity
        {
            TenantName = tenant,
            StoreCode = store,
            OrderNo = order,
            NotificationType = type,
            IdempotencyKey = Guid.NewGuid().ToString("N"),
            Status = NotificationOutboxService.Pending,
            MaxAttempts = NotificationOutboxService.DefaultMaxAttempts,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };

        private void EnsureReady()
        {
            if (!_fixture.IsAvailable)
            {
                Assert.True(_fixture.IsAvailable, _fixture.UnavailableReason ?? "SQL Server test fixture unavailable.");
            }
        }

        private sealed class StubOutboxService : LMS.Master.BusinessSerive.Interfaces.INotificationOutboxService
        {
            public Task<NotificationOutboxDto> CreateOrGetAsync(string tenantName, string storeCode, NotificationOutboxCreateRequestDto request, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxDto>(null);
            public Task<IReadOnlyList<long>> FindPendingInspectionIdsAsync(string tenantName, string storeCode, int batchSize, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<long>>(Array.Empty<long>());
            public Task<IReadOnlyList<NotificationOutboxDto>> FindPendingInspectionAsync(int batchSize, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<NotificationOutboxDto>>(Array.Empty<NotificationOutboxDto>());
            public Task<NotificationOutboxDto> ClaimInspectionAsync(string tenantName, string storeCode, long id, int leaseSeconds, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxDto>(null);
            public Task<NotificationOutboxDto> RenewInspectionClaimAsync(string tenantName, string storeCode, long id, string claimToken, int leaseSeconds, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxDto>(null);
            public Task<NotificationOutboxDto> MarkInspectionSentAsync(string tenantName, string storeCode, long id, string claimToken, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxDto>(null);
            public Task<NotificationOutboxDto> MarkInspectionFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxDto>(null);
            public Task<NotificationOutboxDto> MarkInspectionTerminalFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxDto>(null);
            public Task<NotificationOutboxDto> ClaimAsync(string tenantName, string storeCode, long id, int leaseSeconds, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxDto>(null);
            public Task<NotificationOutboxDto> MarkSentAsync(string tenantName, string storeCode, long id, string claimToken, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxDto>(null);
            public Task<NotificationOutboxDto> MarkFailedAsync(string tenantName, string storeCode, long id, string claimToken, string lastError, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxDto>(null);
            public Task<IReadOnlyList<NotificationOutboxRecipientDto>> InitializeInspectionRecipientsAsync(long notificationId, string tenantName, string storeCode, IReadOnlyList<NotificationOutboxRecipientDto> recipients, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<NotificationOutboxRecipientDto>>(Array.Empty<NotificationOutboxRecipientDto>());
            public Task<IReadOnlyList<NotificationOutboxRecipientDto>> GetInspectionRecipientsAsync(long notificationId, string tenantName, string storeCode, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<NotificationOutboxRecipientDto>>(Array.Empty<NotificationOutboxRecipientDto>());
            public Task<NotificationOutboxRecipientDto> ClaimInspectionRecipientAsync(long notificationId, string tenantName, string storeCode, long recipientId, int leaseSeconds, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxRecipientDto>(null);
            public Task<NotificationOutboxRecipientDto> RenewInspectionRecipientClaimAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, int leaseSeconds, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxRecipientDto>(null);
            public Task<NotificationOutboxRecipientDto> MarkInspectionRecipientSentAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxRecipientDto>(null);
            public Task<NotificationOutboxRecipientDto> MarkInspectionRecipientFailedAsync(long notificationId, string tenantName, string storeCode, long recipientId, string claimToken, string lastError, System.Threading.CancellationToken cancellationToken = default) => Task.FromResult<NotificationOutboxRecipientDto>(null);
        }
    }

    public sealed class NotificationOutboxSqlServerFixture : IAsyncLifetime
    {
        private readonly string _databaseName = $"LmsNotificationOutboxTests_{Guid.NewGuid():N}";
        private DbContextOptions<MasterDbContext> _options;
        public bool IsAvailable { get; private set; }
        public string UnavailableReason { get; private set; }
        private string ConnectionString => $"Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;Initial Catalog={_databaseName};TrustServerCertificate=True;MultipleActiveResultSets=True";

        public async Task InitializeAsync()
        {
            try
            {
                _options = new DbContextOptionsBuilder<MasterDbContext>().UseSqlServer(ConnectionString).Options;
                await using var db = new MasterDbContext(_options);
                await db.Database.MigrateAsync();
                IsAvailable = true;
            }
            catch (Exception ex)
            {
                IsAvailable = false;
                UnavailableReason = $"SQL Server LocalDB unavailable: {ex.GetType().Name}: {ex.Message}";
            }
        }

        public MasterDbContext CreateDbContext() => new MasterDbContext(_options);

        public async Task DisposeAsync()
        {
            if (IsAvailable)
            {
                try
                {
                    await using var db = new MasterDbContext(_options);
                    await db.Database.EnsureDeletedAsync();
                }
                catch
                {
                }
            }
        }
    }
}
