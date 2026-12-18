using LMSWebUI.Models.DashBoard;
using LMSWebUI.Models;
using LMSWebUI.Models.Customer;
using LMSWebUI.Services;
using LMSClientFactory.Helper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RestSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LMSWebUI.Controllers
{
    public class DashboardController : Controller
    {
        private const string AccessTokenSessionKey = "AccessToken";
        private const string AllowedStoresSessionKey = "TenantAllowedStores";
        private const string OnboardingDismissedSessionKey = "TenantOnboardingDismissed";
        private const string OnboardingCompletedSessionKey = "TenantOnboardingCompleted";

        private readonly ILoginApiClient _loginApi;
        private readonly ICustomerApiClient _customerApi;
        private readonly IConfiguration _configuration;
        private readonly ILogger<DashboardController> _logger;
        private readonly string _onboardingDiagnosticsLogPath;
        private static readonly SemaphoreSlim OnboardingDiagnosticsFileLock = new SemaphoreSlim(1, 1);

        public DashboardController(ILoginApiClient loginApi, ICustomerApiClient customerApi, IConfiguration configuration, ILogger<DashboardController> logger, IWebHostEnvironment hostEnvironment)
        {
            _loginApi = loginApi;
            _customerApi = customerApi;
            _configuration = configuration;
            _logger = logger;
            var contentRoot = hostEnvironment?.ContentRootPath ?? Directory.GetCurrentDirectory();
            _onboardingDiagnosticsLogPath = Path.Combine(contentRoot, "App_Data", "OnboardingDiagnostics.log");
        }

        public IActionResult MyDashboard()
        {
            var tenantName = HttpContext.Session.GetString("TenantName");
            var tenantStore = HttpContext.Session.GetString("TenantStore");

            if (string.IsNullOrWhiteSpace(tenantName) || string.IsNullOrWhiteSpace(tenantStore))
            {
                return RedirectToAction("Login", "Login");
            }

            return RedirectToAction(nameof(Index));
        }

        public async Task<IActionResult> Index(string searchMode = "customer", bool skipOnboardingGate = false)
        {
            string tenantName = HttpContext.Session.GetString("TenantName");
            string tenanStore = HttpContext.Session.GetString("TenantStore");
            string userRole = HttpContext.Session.GetString("UserRole");
            var isSuperAdminUser = string.Equals(userRole, "SuperAdmin", System.StringComparison.OrdinalIgnoreCase);

            if (!isSuperAdminUser)
            {
                var storeScopeValidation = await ValidateSessionStoreScopeAsync(tenantName, tenanStore);
                if (!storeScopeValidation.IsValid)
                {
                    TempData["UserMessage"] = JsonConvert.SerializeObject(new MessageDto
                    {
                        CssClassName = "alert alert-danger",
                        Title = "Failed.",
                        DisplayMessage = storeScopeValidation.Message
                    });

                    return RedirectToAction("Login", "Login");
                }
            }

            var onboardingState = (IsDismissed: false, IsCompleted: false);
            var onboardingStateLoaded = false;

            if (!skipOnboardingGate && ShouldApplyTenantOnboardingGate(userRole))
            {
                onboardingState = await GetTenantOnboardingStateAsync(tenantName);
                onboardingStateLoaded = true;
                if (!onboardingState.IsDismissed)
                {
                    _logger?.LogInformation(
                        "Redirecting to onboarding from dashboard index for tenant {Tenant}. Reason=NotDismissed, IsCompleted={IsCompleted}",
                        RedactTenant(tenantName),
                        onboardingState.IsCompleted);
                    return RedirectToAction(nameof(Onboarding));
                }
            }
            else if (skipOnboardingGate)
            {
                _logger?.LogInformation("Bypassing onboarding gate from dashboard index navigation for tenant {Tenant}.", RedactTenant(tenantName));
            }

            var tenantInfoDto = new TenantInfoDto
            {
                TenantName = tenantName,
                TenantStore = tenanStore,
                StoreName = tenanStore,
                IsStoreActive = true
            };

            if (!isSuperAdminUser)
            {
                tenantInfoDto.ActiveStores = await GetActiveDashboardStoresAsync(tenantName, tenanStore);
                var currentStore = tenantInfoDto.ActiveStores.FirstOrDefault(x =>
                    string.Equals(x.StoreCode, tenanStore, StringComparison.OrdinalIgnoreCase));
                if (currentStore != null)
                {
                    tenantInfoDto.StoreName = currentStore.StoreName;
                    tenantInfoDto.IsStoreActive = currentStore.IsActive;
                }
            }

            var isTenantAdminUser = IsStoreManagementRole(userRole);
            var isAdminUser = isTenantAdminUser || isSuperAdminUser;

            var shouldShowSubscriptionSpotlight = false;
            string subscriptionPlanCode = null;
            string normalizedSubscriptionStatus = null;
            string rawSubscriptionStatus = null;
            DateTime? dashboardTrialEndUtc = null;
            int? dashboardTrialDaysRemaining = null;
            string subscriptionBillingState = "missing";
            string subscriptionBillingHeadline = "Subscription details unavailable";
            string subscriptionBillingMessage = "We could not load subscription data right now. Open plans to review your subscription and billing options.";
            bool showSubscriptionBillingCard = !isSuperAdminUser;
            bool canManageSubscriptionBilling = isTenantAdminUser;
            bool showTrialProgress = false;
            int trialProgressPercent = 0;
            DateTime? subscriptionExpiryUtc = null;
            if (!isSuperAdminUser && ShouldApplyTenantOnboardingGate(userRole))
            {
                if (!onboardingStateLoaded)
                {
                    onboardingState = await GetTenantOnboardingStateAsync(tenantName);
                    onboardingStateLoaded = true;
                }

                shouldShowSubscriptionSpotlight = onboardingState.IsDismissed;
                var profile = await GetTenantProfileAsync(tenantName);
                DateTime? trialEndUtc = profile?.TrialEndUtc;
                if (!trialEndUtc.HasValue)
                {
                    var claimValue = GetJwtClaimValue(HttpContext.Session.GetString(AccessTokenSessionKey), "trialEndUtc");
                    if (DateTime.TryParse(claimValue, null, DateTimeStyles.RoundtripKind, out var parsedTrialEndUtc))
                    {
                        trialEndUtc = parsedTrialEndUtc.ToUniversalTime();
                    }
                }

                var subscriptionStatus = !string.IsNullOrWhiteSpace(profile?.SubscriptionStatus)
                    ? profile.SubscriptionStatus
                    : GetJwtClaimValue(HttpContext.Session.GetString(AccessTokenSessionKey), "subscriptionStatus");

                rawSubscriptionStatus = subscriptionStatus;

                subscriptionPlanCode = profile?.PlanCode;
                normalizedSubscriptionStatus = NormalizeSubscriptionStatus(subscriptionStatus, trialEndUtc);
                subscriptionExpiryUtc = ResolveSubscriptionExpiryUtc(subscriptionStatus, normalizedSubscriptionStatus, trialEndUtc);

                var trialDays = trialEndUtc.HasValue
                    ? (int?)ComputeTrialDaysRemaining(trialEndUtc.Value)
                    : null;

                if (IsTrialActiveSubscription(rawSubscriptionStatus) && trialEndUtc.HasValue)
                {
                    dashboardTrialEndUtc = trialEndUtc;
                    dashboardTrialDaysRemaining = trialDays;
                }

                var billingCardState = BuildSubscriptionBillingCardState(
                    rawSubscriptionStatus,
                    normalizedSubscriptionStatus,
                    trialEndUtc,
                    trialDays,
                    subscriptionPlanCode);

                subscriptionBillingState = billingCardState.State;
                subscriptionBillingHeadline = billingCardState.Headline;
                subscriptionBillingMessage = billingCardState.Message;
                showTrialProgress = billingCardState.ShowTrialProgress;
                trialProgressPercent = billingCardState.TrialProgressPercent;

            }

            tenantInfoDto.SubscriptionStatus = normalizedSubscriptionStatus;
            tenantInfoDto.TrialEndUtc = dashboardTrialEndUtc;
            tenantInfoDto.TrialDaysRemaining = dashboardTrialDaysRemaining;

            ViewData["IsAdminUser"] = isAdminUser;
            ViewData["UserRole"] = string.IsNullOrWhiteSpace(userRole) ? "StoreUser" : userRole;
            ViewData["HideSidebar"] = true;
            ViewData["SearchMode"] = string.Equals(searchMode, "invoice", System.StringComparison.OrdinalIgnoreCase)
                ? "invoice"
                : "customer";
            ViewData["DashboardTitle"] = isSuperAdminUser
                ? "Super Admin Dashboard"
                : isAdminUser
                    ? $"Admin Dashboard - {tenanStore} Store"
                    : $"Welcome to {tenanStore} Store";
            ViewData["CanResumeOnboarding"] = ShouldApplyTenantOnboardingGate(userRole);
            ViewData["ShowSubscriptionSpotlight"] = shouldShowSubscriptionSpotlight;
            ViewData["CurrentPlanCode"] = subscriptionPlanCode;
            ViewData["CurrentSubscriptionStatus"] = normalizedSubscriptionStatus;
            ViewData["RawSubscriptionStatus"] = rawSubscriptionStatus;
            ViewData["ShowSubscriptionBillingCard"] = showSubscriptionBillingCard;
            ViewData["SubscriptionBillingState"] = subscriptionBillingState;
            ViewData["SubscriptionBillingHeadline"] = subscriptionBillingHeadline;
            ViewData["SubscriptionBillingMessage"] = subscriptionBillingMessage;
            ViewData["SubscriptionBillingShowTrialProgress"] = showTrialProgress;
            ViewData["SubscriptionBillingTrialProgressPercent"] = trialProgressPercent;
            ViewData["SubscriptionExpiryUtc"] = subscriptionExpiryUtc;
            ViewData["SubscriptionBillingCanManageActions"] = canManageSubscriptionBilling;

            return View(tenantInfoDto);
        }

        [HttpGet]
        public async Task<JsonResult> GetCustomerOrderHistory(
            string custCode,
            int page = 1,
            int pageSize = 10,
            string status = null,
            string searchText = null,
            string fromDate = null,
            string toDate = null)
        {
            var tenantName = HttpContext.Session.GetString("TenantName")?.Trim();
            var storeCode = HttpContext.Session.GetString("TenantStore")?.Trim();
            var normalizedCustCode = custCode?.Trim();

            if (string.IsNullOrWhiteSpace(tenantName) || string.IsNullOrWhiteSpace(storeCode))
            {
                return Json(new { success = false, message = "Session expired. Please log in again." });
            }

            if (string.IsNullOrWhiteSpace(normalizedCustCode))
            {
                return Json(new { success = false, message = "Please select a customer." });
            }

            if (!TryParseDashboardDate(fromDate, out var parsedFromDate)
                || !TryParseDashboardDate(toDate, out var parsedToDate))
            {
                return Json(new { success = false, message = "The selected date range is invalid." });
            }

            try
            {
                var response = await _customerApi.SendRequestAsync<CustomerOrderHistoryResponseDto>(
                    "/GetCustomerOrderHistory",
                    new Dictionary<string, string>
                    {
                        { "tenantName", tenantName },
                        { "storeCode", storeCode },
                        { "custCode", normalizedCustCode },
                        { "page", Math.Max(1, page).ToString(CultureInfo.InvariantCulture) },
                        { "pageSize", pageSize.ToString(CultureInfo.InvariantCulture) },
                        { "status", status?.Trim() ?? string.Empty },
                        { "searchText", searchText?.Trim() ?? string.Empty },
                        { "fromDate", parsedFromDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty },
                        { "toDate", parsedToDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty }
                    },
                    Method.GET);

                var safePage = Math.Max(1, page);
                var responsePage = response?.Page > 0 ? response.Page : safePage;
                var safePageSize = Math.Max(1, response?.PageSize > 0 ? response.PageSize : pageSize);
                var responseOrders = response?.Orders ?? new List<LaundryOrderDto>();
                var normalizedRequestedStatus = NormalizeOrderHistoryStatusKey(status);
                var shouldEnforceLocalStatusFilter = ShouldEnforceLocalStatusFilter(responseOrders, normalizedRequestedStatus);

                if (!shouldEnforceLocalStatusFilter)
                {
                    return Json(new
                    {
                        success = true,
                        customerCode = normalizedCustCode,
                        response?.Summary,
                        response?.StatusCounts,
                        orders = responseOrders,
                        page = responsePage,
                        pageSize = safePageSize,
                        totalCount = response?.TotalCount ?? responseOrders.Count,
                        totalPages = response?.TotalPages ?? 0
                    });
                }

                var filteredOrders = ApplyCustomerOrderHistoryStatusFilter(responseOrders, normalizedRequestedStatus);
                var totalCount = filteredOrders.Count;
                var totalPages = totalCount <= 0
                    ? 0
                    : (int)Math.Ceiling(totalCount / (double)safePageSize);
                var effectivePage = totalPages <= 0 ? 1 : Math.Min(responsePage, totalPages);
                var pagedOrders = totalCount <= 0
                    ? new List<LaundryOrderDto>()
                    : filteredOrders
                        .Skip((effectivePage - 1) * safePageSize)
                        .Take(safePageSize)
                        .ToList();

                return Json(new
                {
                    success = true,
                    customerCode = normalizedCustCode,
                    response?.Summary,
                    response?.StatusCounts,
                    orders = pagedOrders,
                    page = effectivePage,
                    pageSize = safePageSize,
                    totalCount = totalCount,
                    totalPages = totalPages
                });
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Customer order history request failed for the selected dashboard customer.");
                return Json(new { success = false, message = "Unable to load customer order history." });
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SwitchStore(string storeCode)
        {
            var tenantName = HttpContext.Session.GetString("TenantName");
            var currentStore = HttpContext.Session.GetString("TenantStore");
            var userRole = HttpContext.Session.GetString("UserRole");

            if (string.IsNullOrWhiteSpace(tenantName)
                || string.IsNullOrWhiteSpace(currentStore)
                || string.IsNullOrWhiteSpace(userRole)
                || string.IsNullOrWhiteSpace(storeCode))
            {
                return RedirectToAction("Login", "Login");
            }

            var activeStores = await GetActiveDashboardStoresAsync(tenantName, currentStore);
            var selectedStore = activeStores.FirstOrDefault(x =>
                string.Equals(x.StoreCode, storeCode.Trim(), StringComparison.OrdinalIgnoreCase)
                && x.IsActive);

            if (selectedStore == null)
            {
                TempData["UserMessage"] = JsonConvert.SerializeObject(new MessageDto
                {
                    CssClassName = "alert alert-danger",
                    Title = "Store switch blocked.",
                    DisplayMessage = "The selected store is not active or is not authorized for this account."
                });
                return RedirectToAction(nameof(Index));
            }

            HttpContext.Session.SetString("TenantStore", selectedStore.StoreCode);
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> Onboarding()
        {
            var tenantName = HttpContext.Session.GetString("TenantName");
            var tenantStore = HttpContext.Session.GetString("TenantStore");
            var userRole = HttpContext.Session.GetString("UserRole");

            if (!ShouldApplyTenantOnboardingGate(userRole))
            {
                return RedirectToAction(nameof(Index));
            }

            var storeScopeValidation = await ValidateSessionStoreScopeAsync(tenantName, tenantStore);
            if (!storeScopeValidation.IsValid)
            {
                TempData["UserMessage"] = JsonConvert.SerializeObject(new MessageDto
                {
                    CssClassName = "alert alert-danger",
                    Title = "Failed.",
                    DisplayMessage = storeScopeValidation.Message
                });

                return RedirectToAction("Login", "Login");
            }
            var profile = await GetTenantProfileAsync(tenantName);
            var onboardingState = await GetTenantOnboardingStateAsync(tenantName);

            DateTime? trialEndUtc = profile?.TrialEndUtc;
            if (!trialEndUtc.HasValue)
            {
                var claimValue = GetJwtClaimValue(HttpContext.Session.GetString(AccessTokenSessionKey), "trialEndUtc");
                if (DateTime.TryParse(claimValue, null, DateTimeStyles.RoundtripKind, out var parsedTrialEndUtc))
                {
                    trialEndUtc = parsedTrialEndUtc.ToUniversalTime();
                }
            }

            var subscriptionStatus = !string.IsNullOrWhiteSpace(profile?.SubscriptionStatus)
                ? profile.SubscriptionStatus
                : GetJwtClaimValue(HttpContext.Session.GetString(AccessTokenSessionKey), "subscriptionStatus");

            var normalizedSubscriptionStatus = NormalizeSubscriptionStatus(subscriptionStatus, trialEndUtc);
            var registeredDomains = ResolveRegisteredDomains(profile, tenantName);
            var backupServiceStatus = ResolveBackupServiceStatus(profile);
            var subscriptionExpiryUtc = ResolveSubscriptionExpiryUtc(subscriptionStatus, normalizedSubscriptionStatus, trialEndUtc);
            var checklistProgress = await ResolveOnboardingChecklistProgressAsync(tenantName, tenantStore);

            int? trialDaysRemaining = null;
            if (trialEndUtc.HasValue)
            {
                trialDaysRemaining = (int)Math.Ceiling((trialEndUtc.Value.ToUniversalTime() - DateTime.UtcNow).TotalDays);
            }

            var isTrialSubscription = string.Equals(normalizedSubscriptionStatus, "Trial", StringComparison.OrdinalIgnoreCase);
            var storeTrialEndUtc = isTrialSubscription ? trialEndUtc : null;
            var storeTrialDaysRemaining = isTrialSubscription ? trialDaysRemaining : (int?)null;

            var model = new TenantOnboardingViewModel
            {
                TenantName = string.IsNullOrWhiteSpace(profile?.TenantName)
                    ? (HttpContext.Session.GetString("TenantBusinessName") ?? tenantName)
                    : profile.TenantName,
                TenantStore = tenantStore,
                PlanCode = profile?.PlanCode,
                PlanName = profile?.PlanCode,
                SubscriptionStatus = normalizedSubscriptionStatus,
                AccountStatus = normalizedSubscriptionStatus,
                TrialEndUtc = trialEndUtc,
                SubscriptionExpiryUtc = subscriptionExpiryUtc,
                TrialDaysRemaining = trialDaysRemaining,
                RegisteredDomains = registeredDomains,
                BackupServiceStatus = backupServiceStatus,
                StorePlanCode = profile?.PlanCode,
                StoreSubscriptionStatus = normalizedSubscriptionStatus,
                StoreTrialEndUtc = storeTrialEndUtc,
                StoreTrialDaysRemaining = storeTrialDaysRemaining,
                IsBusinessStoreSettingsCompleted = checklistProgress.IsBusinessStoreSettingsCompleted,
                IsLaundryPricesCompleted = checklistProgress.IsLaundryPricesCompleted,
                IsBarcodeTagsCompleted = checklistProgress.IsBarcodeTagsCompleted,
                IsFirstCustomerCompleted = checklistProgress.IsFirstCustomerCompleted,
                IsFirstOrderCompleted = checklistProgress.IsFirstOrderCompleted,
                IsOnboardingCompleted = onboardingState.IsCompleted
            };

            ViewData["OnboardingDemoUrl"] = _configuration["TenantOnboarding:DemoUrl"];
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SkipOnboarding()
        {
            var tenantName = HttpContext.Session.GetString("TenantName");
            var userRole = HttpContext.Session.GetString("UserRole");

            await WriteOnboardingDiagnosticsAsync(
                operation: nameof(SkipOnboarding),
                stage: "Requested",
                httpStatus: null,
                businessStatus: null,
                responseKeys: null,
                hasConfigurationJson: null,
                hasDismissedTimestamp: null,
                hasCompletedTimestamp: null);

            _logger?.LogInformation("SkipOnboarding requested for tenant {Tenant}.", RedactTenant(tenantName));

            if (string.IsNullOrWhiteSpace(tenantName) || !ShouldApplyTenantOnboardingGate(userRole))
            {
                await WriteOnboardingDiagnosticsAsync(
                    operation: nameof(SkipOnboarding),
                    stage: "SkippedInvalidTenantOrRole",
                    httpStatus: null,
                    businessStatus: null,
                    responseKeys: null,
                    hasConfigurationJson: null,
                    hasDismissedTimestamp: null,
                    hasCompletedTimestamp: null);

                _logger?.LogWarning(
                    "SkipOnboarding skipped. TenantPresent={TenantPresent}, UserRole={UserRole}",
                    !string.IsNullOrWhiteSpace(tenantName),
                    string.IsNullOrWhiteSpace(userRole) ? "<empty>" : userRole);
                return RedirectToAction(nameof(Index));
            }

            var saveResult = await SaveTenantOnboardingStateAsync(tenantName, isCompleted: false, operationName: nameof(SkipOnboarding));
            if (!saveResult.Success)
            {
                await WriteOnboardingDiagnosticsAsync(
                    operation: nameof(SkipOnboarding),
                    stage: "SaveFailed",
                    httpStatus: null,
                    businessStatus: null,
                    responseKeys: null,
                    hasConfigurationJson: null,
                    hasDismissedTimestamp: null,
                    hasCompletedTimestamp: null);

                _logger?.LogWarning("SkipOnboarding persistence failed for tenant {Tenant}. Reason={Reason}", RedactTenant(tenantName), saveResult.ErrorMessage);
                TempData["OnboardingError"] = string.IsNullOrWhiteSpace(saveResult.ErrorMessage)
                    ? "Unable to save your onboarding preference. Please try again."
                    : saveResult.ErrorMessage;
                return RedirectToAction(nameof(Onboarding));
            }

            var dismissedSessionKey = GetTenantScopedSessionKey(OnboardingDismissedSessionKey, tenantName);
            HttpContext.Session.SetString(dismissedSessionKey, "1");
            await WriteOnboardingDiagnosticsAsync(
                operation: nameof(SkipOnboarding),
                stage: "Succeeded",
                httpStatus: "200",
                businessStatus: "200",
                responseKeys: null,
                hasConfigurationJson: true,
                hasDismissedTimestamp: true,
                hasCompletedTimestamp: false);
            _logger?.LogInformation("SkipOnboarding succeeded for tenant {Tenant}. Redirecting to dashboard index.", RedactTenant(tenantName));
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CompleteOnboarding()
        {
            var tenantName = HttpContext.Session.GetString("TenantName");
            var userRole = HttpContext.Session.GetString("UserRole");

            await WriteOnboardingDiagnosticsAsync(
                operation: nameof(CompleteOnboarding),
                stage: "Requested",
                httpStatus: null,
                businessStatus: null,
                responseKeys: null,
                hasConfigurationJson: null,
                hasDismissedTimestamp: null,
                hasCompletedTimestamp: null);

            _logger?.LogInformation("CompleteOnboarding requested for tenant {Tenant}.", RedactTenant(tenantName));

            if (string.IsNullOrWhiteSpace(tenantName) || !ShouldApplyTenantOnboardingGate(userRole))
            {
                await WriteOnboardingDiagnosticsAsync(
                    operation: nameof(CompleteOnboarding),
                    stage: "SkippedInvalidTenantOrRole",
                    httpStatus: null,
                    businessStatus: null,
                    responseKeys: null,
                    hasConfigurationJson: null,
                    hasDismissedTimestamp: null,
                    hasCompletedTimestamp: null);

                _logger?.LogWarning(
                    "CompleteOnboarding skipped. TenantPresent={TenantPresent}, UserRole={UserRole}",
                    !string.IsNullOrWhiteSpace(tenantName),
                    string.IsNullOrWhiteSpace(userRole) ? "<empty>" : userRole);
                return RedirectToAction(nameof(Index));
            }

            var saveResult = await SaveTenantOnboardingStateAsync(tenantName, isCompleted: true, operationName: nameof(CompleteOnboarding));
            if (!saveResult.Success)
            {
                await WriteOnboardingDiagnosticsAsync(
                    operation: nameof(CompleteOnboarding),
                    stage: "SaveFailed",
                    httpStatus: null,
                    businessStatus: null,
                    responseKeys: null,
                    hasConfigurationJson: null,
                    hasDismissedTimestamp: null,
                    hasCompletedTimestamp: null);

                _logger?.LogWarning("CompleteOnboarding persistence failed for tenant {Tenant}. Reason={Reason}", RedactTenant(tenantName), saveResult.ErrorMessage);
                TempData["OnboardingError"] = string.IsNullOrWhiteSpace(saveResult.ErrorMessage)
                    ? "Unable to save your onboarding completion. Please try again."
                    : saveResult.ErrorMessage;
                return RedirectToAction(nameof(Onboarding));
            }

            var dismissedSessionKey = GetTenantScopedSessionKey(OnboardingDismissedSessionKey, tenantName);
            var completedSessionKey = GetTenantScopedSessionKey(OnboardingCompletedSessionKey, tenantName);

            HttpContext.Session.SetString(dismissedSessionKey, "1");
            HttpContext.Session.SetString(completedSessionKey, "1");
            await WriteOnboardingDiagnosticsAsync(
                operation: nameof(CompleteOnboarding),
                stage: "Succeeded",
                httpStatus: "200",
                businessStatus: "200",
                responseKeys: null,
                hasConfigurationJson: true,
                hasDismissedTimestamp: true,
                hasCompletedTimestamp: true);
            _logger?.LogInformation("CompleteOnboarding succeeded for tenant {Tenant}. Redirecting to dashboard index.", RedactTenant(tenantName));
            return RedirectToAction(nameof(Index));
        }

        private bool ShouldApplyTenantOnboardingGate(string userRole)
        {
            var role = string.IsNullOrWhiteSpace(userRole) ? "StoreUser" : userRole.Trim();
            return !string.Equals(role, "SuperAdmin", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsStoreManagementRole(string userRole)
        {
            var role = string.IsNullOrWhiteSpace(userRole) ? string.Empty : userRole.Trim();
            if (string.IsNullOrWhiteSpace(role))
            {
                return false;
            }

            return string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(role, "Owner", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(role, "StoreOwner", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(role, "TenantOwner", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(role, "TenantAdmin", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(role, "StoreAdmin", StringComparison.OrdinalIgnoreCase);
        }

        private async Task<(bool IsValid, string Message)> ValidateSessionStoreScopeAsync(string tenantName, string tenantStore)
        {
            if (string.IsNullOrWhiteSpace(tenantName) || string.IsNullOrWhiteSpace(tenantStore))
            {
                return (false, "Session expired. Please log in again.");
            }

            var normalizedStoreCode = tenantStore.Trim();

            var allowedStores = (HttpContext.Session.GetString(AllowedStoresSessionKey) ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (allowedStores.Count > 0
                && !allowedStores.Contains(normalizedStoreCode, StringComparer.OrdinalIgnoreCase))
            {
                return (false, "Selected store is not authorized for this account.");
            }

            try
            {
                var response = await _loginApi.SendRequestAsync<JObject>(
                    "/GetAllStoreStatuses",
                    new Dictionary<string, string>(),
                    Method.GET);

                var statusesToken = response?["StoreStatuses"] ?? response?["storeStatuses"] ?? new JArray();
                var statusesArray = statusesToken as JArray ?? statusesToken?["$values"] as JArray ?? new JArray();

                var hasMatchingActiveStore = statusesArray
                    .Select(x => new
                    {
                        StoreCode = (x?["StoreCode"] ?? x?["storeCode"])?.ToString()?.Trim(),
                        TenantName = (x?["TenantName"] ?? x?["tenantName"])?.ToString()?.Trim(),
                        TenantEmail = (x?["TenantEmail"] ?? x?["tenantEmail"])?.ToString()?.Trim(),
                        IsActive = (bool?)(x?["IsActive"] ?? x?["isActive"]) ?? false
                    })
                    .Any(x => x.IsActive
                        && string.Equals(x.StoreCode, normalizedStoreCode, StringComparison.OrdinalIgnoreCase)
                        && (string.Equals(x.TenantName, tenantName, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(x.TenantEmail, tenantName, StringComparison.OrdinalIgnoreCase)));

                if (!hasMatchingActiveStore)
                {
                    return (false, "Selected store is invalid or inactive. Please log in and choose an active store.");
                }
            }
            catch
            {
                return (false, "Unable to validate your store access right now. Please try again.");
            }

            return (true, string.Empty);
        }

        private async Task<List<DashboardStoreOption>> GetActiveDashboardStoresAsync(string tenantName, string currentStoreCode)
        {
            var activeStores = new List<DashboardStoreOption>();
            if (string.IsNullOrWhiteSpace(tenantName))
            {
                return activeStores;
            }

            var allowedStores = (HttpContext.Session.GetString(AllowedStoresSessionKey) ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            try
            {
                var response = await _loginApi.SendRequestAsync<JObject>(
                    "/GetAllStoreStatuses",
                    new Dictionary<string, string>(),
                    Method.GET);

                var statusesToken = response?["StoreStatuses"] ?? response?["storeStatuses"] ?? new JArray();
                var statusesArray = statusesToken as JArray ?? statusesToken?["$values"] as JArray ?? new JArray();

                activeStores = statusesArray
                    .Select(x => new
                    {
                        StoreCode = (x?["StoreCode"] ?? x?["storeCode"])?.ToString()?.Trim(),
                        StoreName = (x?["StoreName"] ?? x?["storeName"] ?? x?["Name"] ?? x?["name"])?.ToString()?.Trim(),
                        TenantName = (x?["TenantName"] ?? x?["tenantName"])?.ToString()?.Trim(),
                        TenantEmail = (x?["TenantEmail"] ?? x?["tenantEmail"])?.ToString()?.Trim(),
                        IsActive = (bool?)(x?["IsActive"] ?? x?["isActive"]) ?? false
                    })
                    .Where(x => x.IsActive
                        && !string.IsNullOrWhiteSpace(x.StoreCode)
                        && (string.Equals(x.TenantName, tenantName, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(x.TenantEmail, tenantName, StringComparison.OrdinalIgnoreCase))
                        && (allowedStores.Count == 0 || allowedStores.Contains(x.StoreCode)))
                    .Select(x => new DashboardStoreOption
                    {
                        StoreCode = x.StoreCode,
                        StoreName = string.IsNullOrWhiteSpace(x.StoreName) ? x.StoreCode : x.StoreName,
                        IsActive = x.IsActive
                    })
                    .GroupBy(x => x.StoreCode, StringComparer.OrdinalIgnoreCase)
                    .Select(x => x.First())
                    .OrderBy(x => x.StoreName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch
            {
            }

            if (!activeStores.Any(x => string.Equals(x.StoreCode, currentStoreCode, StringComparison.OrdinalIgnoreCase))
                && !string.IsNullOrWhiteSpace(currentStoreCode))
            {
                activeStores.Add(new DashboardStoreOption
                {
                    StoreCode = currentStoreCode.Trim(),
                    StoreName = currentStoreCode.Trim(),
                    IsActive = true
                });
            }

            return activeStores;
        }

        private async Task<(bool IsBusinessStoreSettingsCompleted, bool IsLaundryPricesCompleted, bool IsBarcodeTagsCompleted, bool IsFirstCustomerCompleted, bool IsFirstOrderCompleted)> ResolveOnboardingChecklistProgressAsync(string tenantName, string tenantStore)
        {
            if (string.IsNullOrWhiteSpace(tenantName) || string.IsNullOrWhiteSpace(tenantStore))
            {
                return (false, false, false, false, false);
            }

            var isBusinessStoreSettingsCompleted = await HasStoreConfigurationDataAsync(tenantName, tenantStore);
            var isLaundryPricesCompleted = await HasLaundryPricesAsync(tenantName, tenantStore);
            var isBarcodeTagsCompleted = await HasBarcodeTagSettingsAsync(tenantName, tenantStore);
            var customerNames = await GetCustomerNamesAsync(tenantName, tenantStore);
            var isFirstCustomerCompleted = HasAtLeastOneCustomer(customerNames);
            var isFirstOrderCompleted = await HasAtLeastOneOrderAsync(tenantName, tenantStore, customerNames);

            return (
                isBusinessStoreSettingsCompleted,
                isLaundryPricesCompleted,
                isBarcodeTagsCompleted,
                isFirstCustomerCompleted,
                isFirstOrderCompleted);
        }

        private async Task<List<string>> GetCustomerNamesAsync(string tenantName, string tenantStore)
        {
            var parameters = new Dictionary<string, string>
            {
                { "tenantName", tenantName },
                { "storeCode", tenantStore },
                { "eMail", string.Empty }
            };

            try
            {
                var response = await _customerApi.SendRequestAsync<JObject>("/GetCustomers", parameters, Method.GET);
                return (GetToken(response, "CustomerNames") as JArray)
                    ?.Select(x => x?.ToString())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch
            {
                return null;
            }
        }

        private static bool HasAtLeastOneCustomer(IReadOnlyCollection<string> customerNames)
        {
            return customerNames != null && customerNames.Count > 0;
        }

        private async Task<bool> HasStoreConfigurationDataAsync(string tenantName, string tenantStore)
        {
            var parameters = new Dictionary<string, string>
            {
                { "tenantEmail", tenantName },
                { "storeCode", tenantStore }
            };

            try
            {
                var response = await _loginApi.SendRequestAsync<JObject>("/GetStoreConfiguration", parameters, Method.GET);
                var cfgJson = ExtractConfigurationJson(response, out _);
                if (string.IsNullOrWhiteSpace(cfgJson))
                {
                    return false;
                }

                JObject payload;
                try
                {
                    payload = JObject.Parse(cfgJson);
                }
                catch
                {
                    return false;
                }

                var storeName = GetTokenString(payload, "StoreName");
                var contactPerson = GetTokenString(payload, "ContactPerson");
                var phoneNumber = GetTokenString(payload, "PhoneNumber");
                var email = GetTokenString(payload, "Email");
                var addressLine1 = GetTokenString(payload, "AddressLine1");
                var addressLine2 = GetTokenString(payload, "AddressLine2");
                var city = GetTokenString(payload, "City");
                var state = GetTokenString(payload, "State");
                var postalCode = GetTokenString(payload, "PostalCode");
                var openingTime = GetTokenString(payload, "OpeningTime");
                var closingTime = GetTokenString(payload, "ClosingTime");
                var notes = GetTokenString(payload, "Notes");

                var normalizedStoreName = (storeName ?? string.Empty).Trim();
                var normalizedStoreCode = (tenantStore ?? string.Empty).Trim();

                return !string.IsNullOrWhiteSpace(contactPerson)
                    || !string.IsNullOrWhiteSpace(phoneNumber)
                    || !string.IsNullOrWhiteSpace(email)
                    || !string.IsNullOrWhiteSpace(addressLine1)
                    || !string.IsNullOrWhiteSpace(addressLine2)
                    || !string.IsNullOrWhiteSpace(city)
                    || !string.IsNullOrWhiteSpace(state)
                    || !string.IsNullOrWhiteSpace(postalCode)
                    || !string.IsNullOrWhiteSpace(notes)
                    || (!string.IsNullOrWhiteSpace(normalizedStoreName) && !string.Equals(normalizedStoreName, normalizedStoreCode, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(openingTime) && !string.Equals(openingTime.Trim(), "09:00", StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(closingTime) && !string.Equals(closingTime.Trim(), "21:00", StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return false;
            }
        }

        private async Task<bool> HasLaundryPricesAsync(string tenantName, string tenantStore)
        {
            var parameters = new Dictionary<string, string>
            {
                { "tenantName", tenantName },
                { "storeCode", tenantStore },
                { "includeInactive", "false" }
            };

            try
            {
                var prices = await _customerApi.SendRequestAsync<List<LaundryItemPriceDto>>("/GetLaundryItemPrices", parameters, Method.GET);
                return prices != null && prices.Count > 0;
            }
            catch
            {
                return false;
            }
        }

        private async Task<bool> HasBarcodeTagSettingsAsync(string tenantName, string tenantStore)
        {
            var parameters = new Dictionary<string, string>
            {
                { "tenantName", tenantName },
                { "storeCode", tenantStore }
            };

            try
            {
                var response = await _customerApi.SendRequestAsync<JObject>("/GetBarcodeTagSettings", parameters, Method.GET);
                if (response == null)
                {
                    return false;
                }

                var statusToken = GetToken(response, "StatusCode") ?? GetToken(GetResultSetObject(response), "StatusCode");
                if (statusToken != null
                    && string.Equals(statusToken?.ToString(), "404", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private async Task<bool> HasAtLeastOneOrderAsync(string tenantName, string tenantStore, IReadOnlyCollection<string> customerNames)
        {
            try
            {
                if (customerNames == null || customerNames.Count == 0)
                {
                    return false;
                }

                foreach (var customerName in customerNames)
                {
                    var customerByNameResponse = await _customerApi.SendRequestAsync<JObject>("/GetCustomerByName", new Dictionary<string, string>
                    {
                        { "tenantName", tenantName },
                        { "storeCode", tenantStore },
                        { "customerName", customerName.Trim() }
                    }, Method.GET);

                    var custCode = GetTokenString(customerByNameResponse, "CustCode");
                    if (string.IsNullOrWhiteSpace(custCode))
                    {
                        continue;
                    }

                    var orderResponse = await _customerApi.SendRequestAsync<JObject>("/GetLaundryOrders", new Dictionary<string, string>
                    {
                        { "tenantName", tenantName },
                        { "storeCode", tenantStore },
                        { "custCode", custCode }
                    }, Method.GET);

                    var ordersToken = GetToken(orderResponse, "Orders") ?? GetToken(GetResultSetObject(orderResponse), "Orders");
                    if (ordersToken is JArray orders && orders.Count > 0)
                    {
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        private async Task<LoginIoResponse> GetTenantProfileAsync(string tenantEmail)
        {
            if (string.IsNullOrWhiteSpace(tenantEmail))
            {
                return null;
            }

            var parameters = new Dictionary<string, string>
            {
                { "eMail", tenantEmail }
            };

            try
            {
                return await _loginApi.SendRequestAsync<LoginIoResponse>("/TenantprofileDetails", parameters, Method.GET);
            }
            catch
            {
                return null;
            }
        }

        private async Task<(bool IsDismissed, bool IsCompleted)> GetTenantOnboardingStateAsync(string tenantEmail)
        {
            if (string.IsNullOrWhiteSpace(tenantEmail))
            {
                return (false, false);
            }

            var dismissedSessionKey = GetTenantScopedSessionKey(OnboardingDismissedSessionKey, tenantEmail);
            var completedSessionKey = GetTenantScopedSessionKey(OnboardingCompletedSessionKey, tenantEmail);

            var parameters = new Dictionary<string, string>
            {
                { "tenantEmail", tenantEmail },
                { "storeCode", string.Empty }
            };

            try
            {
                var response = await _loginApi.SendRequestAsync<JObject>("/GetStoreConfiguration", parameters, Method.GET);
                var cfgJson = ExtractConfigurationJson(response, out _);
                if (string.IsNullOrWhiteSpace(cfgJson))
                {
                    HttpContext.Session.Remove(dismissedSessionKey);
                    HttpContext.Session.Remove(completedSessionKey);
                    return (false, false);
                }

                var payload = JObject.Parse(cfgJson);
                var completedUtc = payload["OnboardingCompletedUtc"]?.ToString();
                var dismissedUtc = payload["OnboardingDismissedUtc"]?.ToString();
                var isCompleted = !string.IsNullOrWhiteSpace(completedUtc);
                var isDismissed = isCompleted || !string.IsNullOrWhiteSpace(dismissedUtc);

                if (isDismissed)
                {
                    HttpContext.Session.SetString(dismissedSessionKey, "1");
                }
                else
                {
                    HttpContext.Session.Remove(dismissedSessionKey);
                }

                if (isCompleted)
                {
                    HttpContext.Session.SetString(completedSessionKey, "1");
                }
                else
                {
                    HttpContext.Session.Remove(completedSessionKey);
                }

                return (isDismissed, isCompleted);
            }
            catch
            {
                // Fallback to tenant-scoped session state only when persisted lookup is unavailable.
                var sessionDismissed = string.Equals(HttpContext.Session.GetString(dismissedSessionKey), "1", StringComparison.Ordinal);
                var sessionCompleted = string.Equals(HttpContext.Session.GetString(completedSessionKey), "1", StringComparison.Ordinal);
                return (sessionDismissed, sessionCompleted);
            }
        }

        private async Task<(bool Success, string ErrorMessage)> SaveTenantOnboardingStateAsync(string tenantEmail, bool isCompleted, string operationName)
        {
            if (string.IsNullOrWhiteSpace(tenantEmail))
            {
                await WriteOnboardingDiagnosticsAsync(
                    operation: operationName,
                    stage: "SaveMissingTenantContext",
                    httpStatus: null,
                    businessStatus: null,
                    responseKeys: null,
                    hasConfigurationJson: null,
                    hasDismissedTimestamp: null,
                    hasCompletedTimestamp: null);
                return (false, "Tenant context is missing. Please log in again.");
            }

            _logger?.LogInformation(
                "Onboarding save started. Action={Action}, Tenant={Tenant}, HasTenantEmail={HasTenantEmail}, StoreCodeEmpty={StoreCodeEmpty}, IsCompletedRequest={IsCompletedRequest}",
                operationName,
                RedactTenant(tenantEmail),
                true,
                true,
                isCompleted);

            JObject payload = null;

            var getParams = new Dictionary<string, string>
            {
                { "tenantEmail", tenantEmail },
                { "storeCode", string.Empty }
            };

            try
            {
                var existing = await _loginApi.SendRequestAsync<JObject>("/GetStoreConfiguration", getParams, Method.GET);
                var cfgJson = ExtractConfigurationJson(existing, out _);
                if (!string.IsNullOrWhiteSpace(cfgJson))
                {
                    payload = JObject.Parse(cfgJson);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Onboarding save pre-read failed. Action={Action}, Tenant={Tenant}", operationName, RedactTenant(tenantEmail));
                payload = null;
            }

            payload ??= new JObject();
            payload["TenantName"] = tenantEmail;
            payload["StoreCode"] = string.Empty;

            if (isCompleted)
            {
                payload["OnboardingCompletedUtc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            }

            payload["OnboardingDismissedUtc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

            var request = new
            {
                TenantEmail = tenantEmail,
                StoreCode = string.Empty,
                ConfigurationJson = payload.ToString(Formatting.None),
                UpdatedBy = tenantEmail
            };

            try
            {
                var response = await _loginApi.SendRequestAsync<JObject>("/NewStoreConfiguration", request, Method.POST);
                if (response == null)
                {
                    await WriteOnboardingDiagnosticsAsync(
                        operation: operationName,
                        stage: "SaveNullResponse",
                        httpStatus: null,
                        businessStatus: null,
                        responseKeys: "null",
                        hasConfigurationJson: null,
                        hasDismissedTimestamp: null,
                        hasCompletedTimestamp: null);
                    _logger?.LogWarning("Onboarding save returned null response for tenant {TenantEmail}.", tenantEmail);
                    return (false, "Onboarding service returned an empty response. Please try again.");
                }

                var (statusCode, message) = ParseApiStatus(response);
                var saveResponseShape = DescribeResponseShape(response);
                _logger?.LogInformation(
                    "Onboarding save response received. Action={Action}, Tenant={Tenant}, StatusCode={StatusCode}, HasMessage={HasMessage}, Shape={Shape}",
                    operationName,
                    RedactTenant(tenantEmail),
                    statusCode ?? "<missing>",
                    !string.IsNullOrWhiteSpace(message),
                    saveResponseShape);

                await WriteOnboardingDiagnosticsAsync(
                    operation: operationName,
                    stage: "SaveResponseReceived",
                    httpStatus: NormalizeStatusCode(GetTokenString(response, "StatusCode")),
                    businessStatus: statusCode,
                    responseKeys: saveResponseShape,
                    hasConfigurationJson: !string.IsNullOrWhiteSpace(ExtractConfigurationJson(response, out _)),
                    hasDismissedTimestamp: null,
                    hasCompletedTimestamp: null,
                    validationErrors: DescribeValidationErrors(response));

                if (!string.IsNullOrWhiteSpace(statusCode) && !string.Equals(statusCode, "200", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteOnboardingDiagnosticsAsync(
                        operation: operationName,
                        stage: "SaveBusinessStatusFailure",
                        httpStatus: NormalizeStatusCode(GetTokenString(response, "StatusCode")),
                        businessStatus: statusCode,
                        responseKeys: saveResponseShape,
                        hasConfigurationJson: !string.IsNullOrWhiteSpace(ExtractConfigurationJson(response, out _)),
                        hasDismissedTimestamp: null,
                        hasCompletedTimestamp: null,
                        validationErrors: DescribeValidationErrors(response));
                    return (false, string.IsNullOrWhiteSpace(message) ? "Unable to save onboarding state." : message);
                }

                var verifyResult = await VerifyOnboardingPersistenceAsync(tenantEmail, isCompleted, operationName);
                if (!verifyResult.Success)
                {
                    await WriteOnboardingDiagnosticsAsync(
                        operation: operationName,
                        stage: verifyResult.Inconclusive ? "SaveVerificationInconclusive" : "SaveVerificationFailed",
                        httpStatus: null,
                        businessStatus: null,
                        responseKeys: null,
                        hasConfigurationJson: null,
                        hasDismissedTimestamp: null,
                        hasCompletedTimestamp: null);

                    _logger?.LogWarning("Onboarding save verification failed. Action={Action}, Tenant={Tenant}, Reason={Reason}, Inconclusive={Inconclusive}", operationName, RedactTenant(tenantEmail), verifyResult.ErrorMessage, verifyResult.Inconclusive);

                    // Save call reported success, but read-back verification was inconclusive due
                    // downstream API issues. Do not treat this as persistence failure.
                    if (verifyResult.Inconclusive)
                    {
                        return (true, string.Empty);
                    }

                    return (false, verifyResult.ErrorMessage);
                }

                await WriteOnboardingDiagnosticsAsync(
                    operation: operationName,
                    stage: "SaveAndVerifySucceeded",
                    httpStatus: "200",
                    businessStatus: "200",
                    responseKeys: null,
                    hasConfigurationJson: true,
                    hasDismissedTimestamp: true,
                    hasCompletedTimestamp: isCompleted ? true : false);
                return (true, string.Empty);
            }
            catch (ApiUnavailableException ex)
            {
                await WriteOnboardingDiagnosticsAsync(
                    operation: operationName,
                    stage: "SaveApiUnavailableException",
                    httpStatus: ex.StatusCode?.ToString(CultureInfo.InvariantCulture),
                    businessStatus: null,
                    responseKeys: null,
                    hasConfigurationJson: null,
                    hasDismissedTimestamp: null,
                    hasCompletedTimestamp: null,
                    exception: ex);
                _logger?.LogError(ex, "Onboarding save request failed. Action={Action}, Tenant={Tenant}, HttpStatusCode={HttpStatusCode}, ResponseBodyPresent={ResponseBodyPresent}", operationName, RedactTenant(tenantEmail), ex.StatusCode, !string.IsNullOrWhiteSpace(ex.ResponseContent));
                return (false, "Unable to reach the onboarding service. Please try again.");
            }
            catch (Exception ex)
            {
                await WriteOnboardingDiagnosticsAsync(
                    operation: operationName,
                    stage: "SaveException",
                    httpStatus: null,
                    businessStatus: null,
                    responseKeys: null,
                    hasConfigurationJson: null,
                    hasDismissedTimestamp: null,
                    hasCompletedTimestamp: null,
                    exception: ex);
                _logger?.LogError(ex, "Onboarding save request failed. Action={Action}, Tenant={Tenant}", operationName, RedactTenant(tenantEmail));
                return (false, "Unable to reach the onboarding service. Please try again.");
            }
        }

        private async Task<(bool Success, string ErrorMessage, bool Inconclusive)> VerifyOnboardingPersistenceAsync(string tenantEmail, bool isCompleted, string operationName)
        {
            var parameters = new Dictionary<string, string>
            {
                { "tenantEmail", tenantEmail },
                { "storeCode", string.Empty }
            };

            try
            {
                var persisted = await _loginApi.SendRequestAsync<JObject>("/GetStoreConfiguration", parameters, Method.GET);
                if (persisted == null)
                {
                    await WriteOnboardingDiagnosticsAsync(
                        operation: operationName,
                        stage: "VerifyNullResponse",
                        httpStatus: null,
                        businessStatus: null,
                        responseKeys: "null",
                        hasConfigurationJson: false,
                        hasDismissedTimestamp: false,
                        hasCompletedTimestamp: false);
                    _logger?.LogWarning("Onboarding verification returned null response. Action={Action}, Tenant={Tenant}", operationName, RedactTenant(tenantEmail));
                    return (false, "Unable to confirm onboarding save. Please try again.", true);
                }

                var verifyStatus = ParseApiStatus(persisted);
                _logger?.LogInformation(
                    "Onboarding verification response. Action={Action}, Tenant={Tenant}, StatusCode={StatusCode}, Shape={Shape}",
                    operationName,
                    RedactTenant(tenantEmail),
                    verifyStatus.StatusCode ?? "<missing>",
                    DescribeResponseShape(persisted));

                var cfgJson = ExtractConfigurationJson(persisted, out var payloadSource);

                if (string.IsNullOrWhiteSpace(cfgJson))
                {
                    var wrapperHttpStatus = NormalizeStatusCode(GetTokenString(persisted, "StatusCode"));
                    var businessStatus = NormalizeStatusCode(GetTokenString(payloadSource ?? GetResultSetObject(persisted), "StatusCode"));
                    await WriteOnboardingDiagnosticsAsync(
                        operation: operationName,
                        stage: "VerifyReadBackMissingConfigurationJson",
                        httpStatus: wrapperHttpStatus,
                        businessStatus: businessStatus ?? verifyStatus.StatusCode,
                        responseKeys: DescribeResponseShape(persisted),
                        hasConfigurationJson: false,
                        hasDismissedTimestamp: false,
                        hasCompletedTimestamp: false,
                        validationErrors: DescribeValidationErrors(persisted));
                    _logger?.LogWarning(
                        "Onboarding verification failed. Stage={Stage}, Action={Action}, Tenant={Tenant}, HttpStatus={HttpStatus}, BusinessStatus={BusinessStatus}, WrapperKeys={WrapperKeys}, ExpectedDismissedTimestampExists={ExpectedDismissedTimestampExists}, ExceptionType={ExceptionType}",
                        "VerifyReadBackMissingConfigurationJson",
                        operationName,
                        RedactTenant(tenantEmail),
                        wrapperHttpStatus ?? "<missing>",
                        businessStatus ?? verifyStatus.StatusCode ?? "<missing>",
                        DescribeResponseShape(persisted),
                        false,
                        "<none>");
                    _logger?.LogWarning("Onboarding verification missing ConfigurationJson. Action={Action}, Tenant={Tenant}", operationName, RedactTenant(tenantEmail));
                    return (false, "Unable to confirm onboarding save. Please try again.", false);
                }

                var responseTenant = GetTokenString(payloadSource, "Email")
                    ?? GetTokenString(payloadSource, "TenantEmail")
                    ?? GetTokenString(payloadSource, "TenantName");
                if (!string.IsNullOrWhiteSpace(responseTenant)
                    && !string.Equals(responseTenant.Trim(), tenantEmail.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    await WriteOnboardingDiagnosticsAsync(
                        operation: operationName,
                        stage: "VerifyReadBackTenantMismatch",
                        httpStatus: NormalizeStatusCode(GetTokenString(persisted, "StatusCode")),
                        businessStatus: verifyStatus.StatusCode,
                        responseKeys: DescribeResponseShape(persisted),
                        hasConfigurationJson: true,
                        hasDismissedTimestamp: null,
                        hasCompletedTimestamp: null);
                    _logger?.LogWarning(
                        "Onboarding verification failed. Stage={Stage}, Action={Action}, Tenant={Tenant}, WrapperKeys={WrapperKeys}",
                        "VerifyReadBackTenantMismatch",
                        operationName,
                        RedactTenant(tenantEmail),
                        DescribeResponseShape(persisted));
                    return (false, "Unable to confirm onboarding save. Please try again.", false);
                }

                var j = JObject.Parse(cfgJson);
                var configTenant = GetTokenString(j, "TenantName") ?? GetTokenString(j, "TenantEmail");
                if (!string.IsNullOrWhiteSpace(configTenant)
                    && !string.Equals(configTenant.Trim(), tenantEmail.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    await WriteOnboardingDiagnosticsAsync(
                        operation: operationName,
                        stage: "VerifyReadBackConfigurationTenantMismatch",
                        httpStatus: NormalizeStatusCode(GetTokenString(persisted, "StatusCode")),
                        businessStatus: verifyStatus.StatusCode,
                        responseKeys: DescribeResponseShape(persisted),
                        hasConfigurationJson: true,
                        hasDismissedTimestamp: null,
                        hasCompletedTimestamp: null);
                    _logger?.LogWarning(
                        "Onboarding verification failed. Stage={Stage}, Action={Action}, Tenant={Tenant}, WrapperKeys={WrapperKeys}",
                        "VerifyReadBackConfigurationTenantMismatch",
                        operationName,
                        RedactTenant(tenantEmail),
                        DescribeResponseShape(persisted));
                    return (false, "Unable to confirm onboarding save. Please try again.", false);
                }

                var configStoreCode = GetTokenString(j, "StoreCode");
                var responseStoreCodesToken = GetToken(payloadSource, "Storecodes");
                var responseHasTenantStoreCode = ContainsTenantLevelStoreCode(responseStoreCodesToken);
                var configHasTenantStoreCode = string.IsNullOrWhiteSpace(configStoreCode);

                if (!responseHasTenantStoreCode && !configHasTenantStoreCode)
                {
                    await WriteOnboardingDiagnosticsAsync(
                        operation: operationName,
                        stage: "VerifyReadBackStoreCodeMismatch",
                        httpStatus: NormalizeStatusCode(GetTokenString(persisted, "StatusCode")),
                        businessStatus: verifyStatus.StatusCode,
                        responseKeys: DescribeResponseShape(persisted),
                        hasConfigurationJson: true,
                        hasDismissedTimestamp: null,
                        hasCompletedTimestamp: null);
                    _logger?.LogWarning(
                        "Onboarding verification failed. Stage={Stage}, Action={Action}, Tenant={Tenant}, WrapperKeys={WrapperKeys}, ResponseHasTenantStoreCode={ResponseHasTenantStoreCode}, ConfigHasTenantStoreCode={ConfigHasTenantStoreCode}",
                        "VerifyReadBackStoreCodeMismatch",
                        operationName,
                        RedactTenant(tenantEmail),
                        DescribeResponseShape(persisted),
                        responseHasTenantStoreCode,
                        configHasTenantStoreCode);
                    return (false, "Unable to confirm onboarding save. Please try again.", false);
                }

                var dismissedUtc = GetTokenString(j, "OnboardingDismissedUtc");
                var completedUtc = GetTokenString(j, "OnboardingCompletedUtc");

                var hasDismissed = !string.IsNullOrWhiteSpace(dismissedUtc);
                var hasCompleted = !string.IsNullOrWhiteSpace(completedUtc);

                var dismissedParsed = DateTime.TryParse(dismissedUtc, null, DateTimeStyles.RoundtripKind, out _);
                var completedParsed = DateTime.TryParse(completedUtc, null, DateTimeStyles.RoundtripKind, out _);

                _logger?.LogInformation(
                    "Onboarding verification flags. Action={Action}, Tenant={Tenant}, HasDismissed={HasDismissed}, DismissedParsed={DismissedParsed}, HasCompleted={HasCompleted}, CompletedParsed={CompletedParsed}, IsCompletedRequest={IsCompletedRequest}",
                    operationName,
                    RedactTenant(tenantEmail),
                    hasDismissed,
                    dismissedParsed,
                    hasCompleted,
                    completedParsed,
                    isCompleted);

                if (!hasDismissed)
                {
                    await WriteOnboardingDiagnosticsAsync(
                        operation: operationName,
                        stage: "VerifyMissingDismissedTimestamp",
                        httpStatus: NormalizeStatusCode(GetTokenString(persisted, "StatusCode")),
                        businessStatus: verifyStatus.StatusCode,
                        responseKeys: DescribeResponseShape(persisted),
                        hasConfigurationJson: true,
                        hasDismissedTimestamp: hasDismissed,
                        hasCompletedTimestamp: hasCompleted);
                    return (false, "Your onboarding preference could not be saved. Please try again.", false);
                }

                if (isCompleted && !hasCompleted)
                {
                    await WriteOnboardingDiagnosticsAsync(
                        operation: operationName,
                        stage: "VerifyMissingCompletedTimestamp",
                        httpStatus: NormalizeStatusCode(GetTokenString(persisted, "StatusCode")),
                        businessStatus: verifyStatus.StatusCode,
                        responseKeys: DescribeResponseShape(persisted),
                        hasConfigurationJson: true,
                        hasDismissedTimestamp: hasDismissed,
                        hasCompletedTimestamp: hasCompleted);
                    return (false, "Your onboarding completion could not be saved. Please try again.", false);
                }

                await WriteOnboardingDiagnosticsAsync(
                    operation: operationName,
                    stage: "VerifySucceeded",
                    httpStatus: NormalizeStatusCode(GetTokenString(persisted, "StatusCode")),
                    businessStatus: verifyStatus.StatusCode,
                    responseKeys: DescribeResponseShape(persisted),
                    hasConfigurationJson: true,
                    hasDismissedTimestamp: hasDismissed,
                    hasCompletedTimestamp: hasCompleted);

                return (true, string.Empty, false);
            }
            catch (ApiUnavailableException ex)
            {
                await WriteOnboardingDiagnosticsAsync(
                    operation: operationName,
                    stage: "VerifyApiUnavailableException",
                    httpStatus: ex.StatusCode?.ToString(CultureInfo.InvariantCulture),
                    businessStatus: null,
                    responseKeys: null,
                    hasConfigurationJson: null,
                    hasDismissedTimestamp: null,
                    hasCompletedTimestamp: null,
                    exception: ex);
                _logger?.LogWarning(ex, "Onboarding verification API unavailable. Action={Action}, Tenant={Tenant}, HttpStatusCode={HttpStatusCode}, ResponseBodyPresent={ResponseBodyPresent}", operationName, RedactTenant(tenantEmail), ex.StatusCode, !string.IsNullOrWhiteSpace(ex.ResponseContent));
                return (false, "Unable to confirm onboarding save. Please try again.", true);
            }
            catch (Exception ex)
            {
                await WriteOnboardingDiagnosticsAsync(
                    operation: operationName,
                    stage: "VerifyException",
                    httpStatus: null,
                    businessStatus: null,
                    responseKeys: null,
                    hasConfigurationJson: null,
                    hasDismissedTimestamp: null,
                    hasCompletedTimestamp: null,
                    exception: ex);
                _logger?.LogWarning(ex, "Onboarding save verification request failed. Action={Action}, Tenant={Tenant}", operationName, RedactTenant(tenantEmail));
                return (false, "Unable to confirm onboarding save. Please try again.", true);
            }
        }

        private async Task WriteOnboardingDiagnosticsAsync(
            string operation,
            string stage,
            string httpStatus,
            string businessStatus,
            string responseKeys,
            bool? hasConfigurationJson,
            bool? hasDismissedTimestamp,
            bool? hasCompletedTimestamp,
            Exception exception = null,
            string validationErrors = null)
        {
            var line = string.Join(" | ", new[]
            {
                $"TimestampUtc={DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)}",
                $"Operation={operation ?? "<unknown>"}",
                $"Stage={stage ?? "<unknown>"}",
                $"HttpStatus={httpStatus ?? "<n/a>"}",
                $"BusinessStatus={businessStatus ?? "<n/a>"}",
                $"ResponseKeys={responseKeys ?? "<n/a>"}",
                $"HasConfigurationJson={FormatBool(hasConfigurationJson)}",
                $"HasDismissedTimestamp={FormatBool(hasDismissedTimestamp)}",
                $"HasCompletedTimestamp={FormatBool(hasCompletedTimestamp)}",
                $"ValidationErrors={validationErrors ?? "<none>"}",
                $"ExceptionType={exception?.GetType().Name ?? "<none>"}",
                $"ExceptionMessage={exception?.Message ?? "<none>"}"
            });

            try
            {
                var directory = Path.GetDirectoryName(_onboardingDiagnosticsLogPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                await OnboardingDiagnosticsFileLock.WaitAsync();
                await System.IO.File.AppendAllTextAsync(_onboardingDiagnosticsLogPath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to write onboarding diagnostics file entry.");
            }
            finally
            {
                if (OnboardingDiagnosticsFileLock.CurrentCount == 0)
                {
                    OnboardingDiagnosticsFileLock.Release();
                }
            }
        }

        private static string FormatBool(bool? value)
        {
            return value.HasValue ? (value.Value ? "true" : "false") : "<n/a>";
        }

        private static string DescribeValidationErrors(JObject response)
        {
            if (response == null)
            {
                return null;
            }

            var title = GetTokenString(response, "title");
            var status = GetTokenString(response, "status");
            var errorsToken = GetToken(response, "errors");
            if (errorsToken is not JObject errorsObject)
            {
                return null;
            }

            var keys = string.Join(",", errorsObject.Properties().Select(p => p.Name));
            return $"title={title ?? "<none>"};status={status ?? "<none>"};keys=[{keys}]";
        }

        private static string ExtractConfigurationJson(JObject response, out JObject sourceObject)
        {
            sourceObject = null;
            if (response == null)
            {
                return null;
            }

            foreach (var candidate in EnumerateObjects(response))
            {
                var cfgJson = GetTokenString(candidate, "ConfigurationJson");
                if (!string.IsNullOrWhiteSpace(cfgJson))
                {
                    sourceObject = candidate;
                    return cfgJson;
                }
            }

            return null;
        }

        private static IEnumerable<JObject> EnumerateObjects(JToken token)
        {
            if (token is JObject obj)
            {
                yield return obj;

                foreach (var property in obj.Properties())
                {
                    foreach (var nested in EnumerateObjects(property.Value))
                    {
                        yield return nested;
                    }
                }
            }
            else if (token is JArray array)
            {
                foreach (var item in array)
                {
                    foreach (var nested in EnumerateObjects(item))
                    {
                        yield return nested;
                    }
                }
            }
        }

        private static bool ContainsTenantLevelStoreCode(JToken storeCodesToken)
        {
            if (storeCodesToken == null || storeCodesToken.Type == JTokenType.Null)
            {
                return false;
            }

            if (storeCodesToken is JArray array)
            {
                return array.Any(item => string.IsNullOrWhiteSpace(item?.ToString()));
            }

            return string.IsNullOrWhiteSpace(storeCodesToken.ToString());
        }

        private static (string StatusCode, string Message) ParseApiStatus(JObject response)
        {
            var resultSet = GetResultSetObject(response);
            var resultSetStatus = NormalizeStatusCode(GetTokenString(resultSet, "StatusCode"));
            var resultSetMessage = GetTokenString(resultSet, "Message");
            if (!string.IsNullOrWhiteSpace(resultSetStatus) || !string.IsNullOrWhiteSpace(resultSetMessage))
            {
                return (resultSetStatus, resultSetMessage);
            }

            var rootStatus = GetTokenString(response, "StatusCode");
            var rootMessage = GetTokenString(response, "Message");
            var normalizedRootStatus = NormalizeStatusCode(rootStatus);

            if (!string.IsNullOrWhiteSpace(normalizedRootStatus) || !string.IsNullOrWhiteSpace(rootMessage))
            {
                return (normalizedRootStatus, rootMessage);
            }

            return (null, null);
        }

        private static string NormalizeStatusCode(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var trimmed = value.Trim();
            if (int.TryParse(trimmed, out var numeric))
            {
                return numeric.ToString(CultureInfo.InvariantCulture);
            }

            if (Enum.TryParse<HttpStatusCode>(trimmed, true, out var httpStatus))
            {
                return ((int)httpStatus).ToString(CultureInfo.InvariantCulture);
            }

            return trimmed;
        }

        private static bool TryParseDashboardDate(string value, out DateOnly? date)
        {
            date = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            if (!DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                return false;
            }

            date = parsed;
            return true;
        }

        private static List<LaundryOrderDto> ApplyCustomerOrderHistoryStatusFilter(IEnumerable<LaundryOrderDto> orders, string requestedStatus)
        {
            var source = (orders ?? Enumerable.Empty<LaundryOrderDto>()).ToList();
            var normalizedRequestedStatus = NormalizeOrderHistoryStatusKey(requestedStatus);
            if (string.IsNullOrWhiteSpace(normalizedRequestedStatus))
            {
                return source;
            }

            if (!source.Any(order => !string.IsNullOrWhiteSpace(order?.Status)))
            {
                return source;
            }

            return source
                .Where(order => NormalizeOrderHistoryStatusKey(order?.Status) == normalizedRequestedStatus)
                .ToList();
        }

        private static bool ShouldEnforceLocalStatusFilter(IEnumerable<LaundryOrderDto> orders, string normalizedRequestedStatus)
        {
            if (string.IsNullOrWhiteSpace(normalizedRequestedStatus))
            {
                return false;
            }

            var source = (orders ?? Enumerable.Empty<LaundryOrderDto>()).ToList();
            var ordersWithStatus = source
                .Where(order => !string.IsNullOrWhiteSpace(order?.Status))
                .ToList();

            if (ordersWithStatus.Count == 0)
            {
                return false;
            }

            return ordersWithStatus.Any(order => NormalizeOrderHistoryStatusKey(order?.Status) != normalizedRequestedStatus);
        }

        private static string NormalizeOrderHistoryStatusKey(string status)
        {
            if (string.IsNullOrWhiteSpace(status))
            {
                return string.Empty;
            }

            var normalized = status.Trim().ToLowerInvariant();
            if (normalized == "cancelled" || normalized == "canceled")
            {
                return "canceled";
            }

            return normalized;
        }

        private static JObject GetResultSetObject(JObject source)
        {
            if (source == null)
            {
                return null;
            }

            var resultSet = source["ResultSet"] ?? source["resultSet"] ?? source["Result"] ?? source["result"];
            return resultSet as JObject;
        }

        private static string GetTokenString(JObject source, string name)
        {
            var token = GetToken(source, name);
            return token?.ToString();
        }

        private static JToken GetToken(JObject source, string name)
        {
            if (source == null || string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var direct = source[name];
            if (direct != null)
            {
                return direct;
            }

            var match = source.Properties()
                .FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            return match?.Value;
        }

        private static string DescribeResponseShape(JObject source)
        {
            if (source == null)
            {
                return "null";
            }

            var rootKeys = string.Join(",", source.Properties().Select(p => p.Name));
            var resultSetKeys = GetResultSetObject(source) is JObject rs
                ? string.Join(",", rs.Properties().Select(p => p.Name))
                : string.Empty;

            return string.IsNullOrWhiteSpace(resultSetKeys)
                ? $"root:[{rootKeys}]"
                : $"root:[{rootKeys}] resultSet:[{resultSetKeys}]";
        }

        private static string RedactTenant(string tenantEmail)
        {
            if (string.IsNullOrWhiteSpace(tenantEmail))
            {
                return "<empty>";
            }

            var value = tenantEmail.Trim();
            var atIndex = value.IndexOf('@');
            if (atIndex <= 1)
            {
                return "***";
            }

            return value.Substring(0, 2) + "***" + value.Substring(atIndex);
        }

        private static string GetJwtClaimValue(string jwtToken, string claimName)
        {
            if (string.IsNullOrWhiteSpace(jwtToken) || string.IsNullOrWhiteSpace(claimName))
            {
                return null;
            }

            var parts = jwtToken.Split('.');
            if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[1]))
            {
                return null;
            }

            try
            {
                var payloadSegment = parts[1].Replace('-', '+').Replace('_', '/');
                var padding = payloadSegment.Length % 4;
                if (padding > 0)
                {
                    payloadSegment = payloadSegment.PadRight(payloadSegment.Length + (4 - padding), '=');
                }

                var json = Encoding.UTF8.GetString(Convert.FromBase64String(payloadSegment));
                var payload = JObject.Parse(json);

                var exact = payload[claimName];
                if (exact != null)
                {
                    return exact.ToString();
                }

                var match = payload.Properties()
                    .FirstOrDefault(p => string.Equals(p.Name, claimName, StringComparison.OrdinalIgnoreCase));

                return match?.Value?.ToString();
            }
            catch
            {
                return null;
            }
        }

        private static string GetTenantScopedSessionKey(string baseKey, string tenantEmail)
        {
            var normalizedTenant = string.IsNullOrWhiteSpace(tenantEmail)
                ? string.Empty
                : tenantEmail.Trim().ToLowerInvariant();

            return string.IsNullOrWhiteSpace(normalizedTenant)
                ? baseKey
                : $"{baseKey}:{normalizedTenant}";
        }

        private static string NormalizeSubscriptionStatus(string subscriptionStatus, DateTime? trialEndUtc)
        {
            if (!string.IsNullOrWhiteSpace(subscriptionStatus))
            {
                var normalized = subscriptionStatus.Trim();
                if (string.Equals(normalized, "TrialActive", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalized, "Trial", StringComparison.OrdinalIgnoreCase))
                {
                    if (trialEndUtc.HasValue && trialEndUtc.Value.ToUniversalTime() < DateTime.UtcNow)
                    {
                        return "Expired";
                    }

                    return "Trial";
                }

                if (string.Equals(normalized, "Active", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalized, "Suspended", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(normalized, "Expired", StringComparison.OrdinalIgnoreCase))
                {
                    return normalized;
                }

                return normalized;
            }

            if (trialEndUtc.HasValue)
            {
                return trialEndUtc.Value.ToUniversalTime() >= DateTime.UtcNow ? "Trial" : "Expired";
            }

            return "Not configured";
        }

        private static bool IsTrialActiveSubscription(string subscriptionStatus)
            => string.Equals(subscriptionStatus?.Trim(), "TrialActive", StringComparison.OrdinalIgnoreCase);

        private static string BuildTrialReminderMessage(int daysRemaining)
        {
            if (daysRemaining <= 0)
            {
                return "Your trial period has ended. Upgrade now to continue uninterrupted access.";
            }

            return daysRemaining switch
            {
                15 => "Reminder: 15 days left in your free trial. Explore plans to avoid any interruption.",
                7 => "Reminder: 7 days left in your free trial. Choose a plan and stay uninterrupted.",
                3 => "Reminder: 3 days left in your free trial. Upgrade today to keep your operations running.",
                1 => "Reminder: 1 day left in your free trial. Upgrade now to avoid service interruption.",
                _ => $"Your free trial has {daysRemaining} day(s) remaining."
            };
        }

        private static (string State, string Headline, string Message, bool ShowTrialProgress, int TrialProgressPercent) BuildSubscriptionBillingCardState(
            string rawSubscriptionStatus,
            string normalizedSubscriptionStatus,
            DateTime? trialEndUtc,
            int? trialDaysRemaining,
            string planCode)
        {
            var hasAnyData = !string.IsNullOrWhiteSpace(rawSubscriptionStatus)
                             || !string.IsNullOrWhiteSpace(normalizedSubscriptionStatus)
                             || !string.IsNullOrWhiteSpace(planCode)
                             || trialEndUtc.HasValue;

            if (!hasAnyData)
            {
                return (
                    "missing",
                    "Subscription details unavailable",
                    "We could not load subscription data right now. Open plans to review your subscription and billing options.",
                    false,
                    0);
            }

            var normalized = normalizedSubscriptionStatus?.Trim();
            if (string.Equals(normalized, "Active", StringComparison.OrdinalIgnoreCase))
            {
                return (
                    "paid-active",
                    "Subscription is active",
                    "Your paid subscription is active. Review renewal date and billing details from Subscription Plans.",
                    false,
                    0);
            }

            var isTrialLike = string.Equals(normalized, "Trial", StringComparison.OrdinalIgnoreCase)
                              || IsTrialActiveSubscription(rawSubscriptionStatus)
                              || string.Equals(normalized, "Expired", StringComparison.OrdinalIgnoreCase);

            if (isTrialLike)
            {
                var remaining = trialDaysRemaining ?? 0;
                var progress = ComputeTrialProgressPercent(remaining);

                if (remaining <= 0)
                {
                    return (
                        "trial-expired",
                        "Trial expired",
                        "Your free trial has ended. Renew or upgrade now to continue uninterrupted access.",
                        true,
                        progress);
                }

                if (remaining <= 15)
                {
                    return (
                        "trial-warning",
                        "Trial ending soon",
                        BuildTrialReminderMessage(remaining),
                        true,
                        progress);
                }

                return (
                    "trial-active",
                    "Your 45-Day Free Trial Is Active",
                    BuildTrialReminderMessage(remaining),
                    true,
                    progress);
            }

            return (
                "missing",
                "Subscription details unavailable",
                "We could not determine your subscription status. Open plans to review your subscription and billing options.",
                false,
                0);
        }

        private static int ComputeTrialProgressPercent(int daysRemaining)
        {
            const decimal trialWindowDays = 45m;
            var clampedDays = Math.Max(0m, Math.Min(trialWindowDays, daysRemaining));
            var pct = (int)Math.Round((clampedDays / trialWindowDays) * 100m, MidpointRounding.AwayFromZero);
            return Math.Max(0, Math.Min(100, pct));
        }

        private static int ComputeTrialDaysRemaining(DateTime trialEndUtc)
        {
            const int maxTrialDays = 45;
            var days = (int)Math.Ceiling((trialEndUtc.ToUniversalTime() - DateTime.UtcNow).TotalDays);
            return Math.Max(0, Math.Min(maxTrialDays, days));
        }

        private static string ResolveRegisteredDomains(LoginIoResponse profile, string tenantEmail)
        {
            return "Not configured";
        }

        private static string ResolveBackupServiceStatus(LoginIoResponse profile)
        {
            return "Not configured";
        }

        private static DateTime? ResolveSubscriptionExpiryUtc(string rawSubscriptionStatus, string normalizedSubscriptionStatus, DateTime? trialEndUtc)
        {
            if (trialEndUtc.HasValue
                && (string.Equals(normalizedSubscriptionStatus, "Trial", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawSubscriptionStatus, "Trial", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawSubscriptionStatus, "TrialActive", StringComparison.OrdinalIgnoreCase)))
            {
                return trialEndUtc.Value.ToUniversalTime();
            }

            return null;
        }
    }
}