using System;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace LMSWebUI.Services.AI
{
    public sealed class AuthenticatedTenantContext : ITenantContext
    {
        public AuthenticatedTenantContext(IHttpContextAccessor httpContextAccessor)
        {
            var tenantId = httpContextAccessor.HttpContext?.User?.FindFirstValue("tenantId")?.Trim();
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                throw new InvalidOperationException("An authenticated tenant context is required for AI operations.");
            }

            TenantId = tenantId;
        }

        public string TenantId { get; }
    }
}
