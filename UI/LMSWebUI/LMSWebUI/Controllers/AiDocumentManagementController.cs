using System;
using LMSWebUI.Models.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace LMSWebUI.Controllers
{
    [Authorize(Roles = "Admin,SuperAdmin")]
    public sealed class AiDocumentManagementController : Controller
    {
        private readonly AiIntegrationOptions _aiOptions;

        public AiDocumentManagementController(IOptions<AiIntegrationOptions> aiOptions)
        {
            _aiOptions = aiOptions?.Value ?? new AiIntegrationOptions();
        }

        public IActionResult Index()
        {
            var userRole = HttpContext.Session.GetString("UserRole") ?? string.Empty;
            var isAdminUser = string.Equals(userRole, "Admin", StringComparison.OrdinalIgnoreCase);
            var isSuperAdminUser = string.Equals(userRole, "SuperAdmin", StringComparison.OrdinalIgnoreCase);

            if (!isAdminUser && !isSuperAdminUser)
            {
                return RedirectToAction("Index", "Dashboard");
            }

            ViewData["Title"] = "AI Document Management";
            ViewData["UserRole"] = userRole;
            ViewData["AiMaxUploadSizeMb"] = Math.Max(1, _aiOptions.MaxUploadSizeMb);
            return View();
        }
    }
}
