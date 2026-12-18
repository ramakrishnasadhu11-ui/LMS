using System;
using System.Security.Claims;
using LMSWebUI.Services.AI;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace LMSWebUI.Tests
{
    public sealed class TenantContextTests
    {
        [Fact]
        public void TenantId_IsReadFromAuthenticatedTenantClaim()
        {
            var httpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim("tenantId", "tenant-123") },
                    "Test"))
            };

            var context = new AuthenticatedTenantContext(
                new HttpContextAccessor { HttpContext = httpContext });

            Assert.Equal("tenant-123", context.TenantId);
        }

        [Fact]
        public void TenantId_RejectsMissingTenantClaim()
        {
            var httpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim(ClaimTypes.Name, "user@example.com") },
                    "Test"))
            };

            Assert.Throws<InvalidOperationException>(() =>
                new AuthenticatedTenantContext(
                    new HttpContextAccessor { HttpContext = httpContext }));
        }

        [Fact]
        public void TenantId_RejectsWhitespaceTenantClaim()
        {
            var httpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim("tenantId", "   ") },
                    "Test"))
            };

            Assert.Throws<InvalidOperationException>(() =>
                new AuthenticatedTenantContext(
                    new HttpContextAccessor { HttpContext = httpContext }));
        }
    }
}
