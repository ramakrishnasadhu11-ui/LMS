using System;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace LMSWebUI.Controllers
{
    [Authorize(Roles = "Admin,SuperAdmin")]
    public sealed class AiDocumentManagementController : Controller
    {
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
            return View();
        }
    }
}
