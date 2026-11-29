using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.DTO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace LMS.Master.WebApi.Controllers
{
    [Authorize]
    [ApiController]
    [Route("NotificationOutbox")]
    public class NotificationOutboxController : ControllerBase
    {
        private readonly INotificationOutboxService _service;

        public NotificationOutboxController(INotificationOutboxService service)
        {
            _service = service;
        }

        [HttpPost("CreateOrGet")]
        public async Task<ActionResult<NotificationOutboxDto>> CreateOrGet(NotificationOutboxCreateRequestDto request)
        {
            string error = null;
            if (request == null || !TryResolveScope(request.TenantName, request.StoreCode, out var tenant, out var store, out error))
            {
                return BadRequest(error ?? "Invalid data for this operation.");
            }

            return Ok(await _service.CreateOrGetAsync(tenant, store, request));
        }

        [HttpPost("Claim")]
        public async Task<ActionResult<NotificationOutboxDto>> Claim(NotificationOutboxClaimRequestDto request)
        {
            string error = null;
            if (request == null || !TryResolveScope(request.TenantName, request.StoreCode, out var tenant, out var store, out error))
            {
                return BadRequest(error ?? "Invalid data for this operation.");
            }

            var result = await _service.ClaimAsync(tenant, store, request.Id, request.LeaseSeconds);
            return result == null ? Conflict("Notification is not claimable in the requested tenant/store scope.") : Ok(result);
        }

        [HttpPost("MarkSent")]
        public async Task<ActionResult<NotificationOutboxDto>> MarkSent(NotificationOutboxStatusRequestDto request)
            => await UpdateStatus(request, true);

        [HttpPost("MarkFailed")]
        public async Task<ActionResult<NotificationOutboxDto>> MarkFailed(NotificationOutboxStatusRequestDto request)
            => await UpdateStatus(request, false);

        private async Task<ActionResult<NotificationOutboxDto>> UpdateStatus(NotificationOutboxStatusRequestDto request, bool sent)
        {
            string error = null;
            if (request == null || !TryResolveScope(request.TenantName, request.StoreCode, out var tenant, out var store, out error))
            {
                return BadRequest(error ?? "Invalid data for this operation.");
            }

            var result = sent
                ? await _service.MarkSentAsync(tenant, store, request.Id, request.ClaimToken)
                : await _service.MarkFailedAsync(tenant, store, request.Id, request.ClaimToken, request.LastError);
            return result == null ? Conflict("Notification is not in Processing state in the requested tenant/store scope.") : Ok(result);
        }

        private bool TryResolveScope(string requestedTenant, string requestedStore, out string tenant, out string store, out string error)
        {
            tenant = requestedTenant?.Trim();
            store = requestedStore?.Trim();
            var claimTenant = User?.FindFirst("tenantName")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(claimTenant))
            {
                claimTenant = User?.FindFirst("email")?.Value?.Trim();
            }

            if (string.IsNullOrWhiteSpace(claimTenant))
            {
                claimTenant = User?.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value?.Trim();
            }

            var allowedStores = (User?.FindFirst("storeCodes")?.Value ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(value => value.Trim())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var headerTenant = Request?.Headers["X-TenantName"].ToString()?.Trim();
            var headerStore = Request?.Headers["X-StoreCode"].ToString()?.Trim();

            if (string.IsNullOrWhiteSpace(claimTenant) || allowedStores.Count == 0)
            {
                error = "Tenant/store scope claims are required for this operation.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(tenant) || string.IsNullOrWhiteSpace(store))
            {
                error = "Tenant and store are required.";
                return false;
            }

            if (!string.Equals(claimTenant, tenant, StringComparison.OrdinalIgnoreCase))
            {
                error = "Unauthorized tenant access.";
                return false;
            }

            if (!allowedStores.Contains(store, StringComparer.OrdinalIgnoreCase))
            {
                error = "Unauthorized store access.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(headerTenant)
                && !string.Equals(headerTenant, tenant, StringComparison.OrdinalIgnoreCase))
            {
                error = "Tenant scope mismatch.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(headerStore)
                && !string.Equals(headerStore, store, StringComparison.OrdinalIgnoreCase))
            {
                error = "Store scope mismatch.";
                return false;
            }

            tenant = claimTenant;
            error = null;
            return true;
        }
    }
}
