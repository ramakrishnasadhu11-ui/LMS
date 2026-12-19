using System;
using LMS.Master.BusinessSerive.AI.Interfaces;
using Microsoft.AspNetCore.Http;

namespace LMS.Master.WebApi.Services.AI
{
    public sealed class AuthenticatedTenantContext : ITenantContext
    {
        public AuthenticatedTenantContext(IHttpContextAccessor httpContextAccessor)
        {
            var tenantId = httpContextAccessor?.HttpContext?.User?.FindFirst("tenantId")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                throw new InvalidOperationException("An authenticated tenant context is required for AI operations.");
            }

            TenantId = tenantId;
        }

        public string TenantId { get; }
    }
}
