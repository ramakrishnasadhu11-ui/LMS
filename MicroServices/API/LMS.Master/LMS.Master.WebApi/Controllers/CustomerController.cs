using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.DTO;
using LMS.Master.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.WebApi.Controllers
{
    [Authorize]
    [Route("Customer")]
    [ApiController]
    public class CustomerController : ControllerBase
    {
        private readonly ICustomer _customer;
        private readonly IStoreConfigurationProvider _storeConfigurationProvider;

        public CustomerController(ICustomer customer, IStoreConfigurationProvider storeConfigurationProvider = null)
        {
            _customer = customer ?? throw new ArgumentNullException(nameof(customer));
            _storeConfigurationProvider = storeConfigurationProvider;
        }

        /// <summary>
        /// Test Service
        /// </summary>
        /// <returns></returns>
        [AllowAnonymous]
        [HttpGet(nameof(TestService))]
        public string TestService()
        {
            return "I am Live";
        }

        /// <summary>
        /// New Customer
        /// </summary>
        /// <returns></returns>
        [HttpPost(nameof(InsertCustomer))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> InsertCustomer([FromBody] CustomerDto customerDto)
        {
            if (customerDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var insertCustomerResult = await _customer.AddCustomer(customerDto);
            return StatusCode((int)insertCustomerResult.StatusCode, insertCustomerResult.ResultSet);
        }

        /// <summary>
        /// Get Customers
        /// </summary>
        /// <returns></returns>
        [Authorize]
        [HttpGet(nameof(GetCustomers))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public ActionResult GetCustomers(string eMail, string tenantName, string storeCode)
        {
            var getCustomersResult = _customer.GetCustomers(tenantName, storeCode);
            return StatusCode((int)getCustomersResult.StatusCode, getCustomersResult.ResultSet);
        }

        [HttpGet(nameof(SearchCustomers))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public ActionResult SearchCustomers(string searchText, string tenantName, string storeCode)
        {
            var searchCustomersResult = _customer.SearchCustomers(searchText, tenantName, storeCode);
            return StatusCode((int)searchCustomersResult.StatusCode, searchCustomersResult.ResultSet);
        }

        [HttpGet(nameof(GetCustomerByName))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public ActionResult GetCustomerByName(string customerName, string tenantName, string storeCode)
        {
            var customerResult = _customer.GetCustomerByName(customerName, tenantName, storeCode);
            return StatusCode((int)customerResult.StatusCode, customerResult.ResultSet);
        }

        [HttpPut(nameof(UpdateCustomer))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> UpdateCustomer([FromBody] CustomerDto customerDto)
        {
            if (customerDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var updateResult = await _customer.UpdateCustomer(customerDto);
            return StatusCode((int)updateResult.StatusCode, updateResult.ResultSet);
        }

        [HttpDelete(nameof(DeleteCustomer))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> DeleteCustomer(string custCode)
        {
            var deleteResult = await _customer.DeleteCustomer(custCode);
            return StatusCode((int)deleteResult.StatusCode, deleteResult.ResultSet);
        }

        [HttpGet(nameof(GetCustomerPreferences))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerPreferenceDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetCustomerPreferences(string tenantName, string storeCode)
        {
            var preferenceResult = await _customer.GetCustomerPreferences(tenantName, storeCode);
            return StatusCode((int)preferenceResult.StatusCode, preferenceResult.ResultSet);
        }

        [HttpPost(nameof(SaveCustomerPreferences))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SaveCustomerPreferences([FromBody] CustomerPreferenceDto preferenceDto)
        {
            if (preferenceDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var preferenceResult = await _customer.SaveCustomerPreferences(preferenceDto);
            return StatusCode((int)preferenceResult.StatusCode, preferenceResult.ResultSet);
        }

        [HttpGet(nameof(GetPricingRules))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<PricingRulesDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetPricingRules(string tenantName, string storeCode)
        {
            if (!TryResolvePricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var pricingRulesResult = await _customer.GetPricingRules(scopedTenantName, scopedStoreCode);
            return StatusCode((int)pricingRulesResult.StatusCode, pricingRulesResult.ResultSet);
        }

        [HttpPost(nameof(SavePricingRules))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SavePricingRules([FromBody] PricingRulesDto pricingRulesDto)
        {
            if (pricingRulesDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolvePricingScope(pricingRulesDto.TenantName, pricingRulesDto.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            pricingRulesDto.TenantName = scopedTenantName;
            pricingRulesDto.StoreCode = scopedStoreCode;

            var pricingRulesResult = await _customer.SavePricingRules(pricingRulesDto);
            return StatusCode((int)pricingRulesResult.StatusCode, pricingRulesResult.ResultSet);
        }

        private bool TryResolvePricingScope(string requestedTenantName, string requestedStoreCode, out string resolvedTenantName, out string resolvedStoreCode, out string validationError)
        {
            resolvedTenantName = requestedTenantName?.Trim();
            resolvedStoreCode = requestedStoreCode?.Trim();

            if (string.IsNullOrWhiteSpace(resolvedTenantName) || string.IsNullOrWhiteSpace(resolvedStoreCode))
            {
                validationError = "Invalid data for this operation.";
                return false;
            }

            var claimTenant = User?.FindFirst("tenantName")?.Value?.Trim();
            var claimStore = User?.FindFirst("storeCode")?.Value?.Trim();
            var headerTenant = Request?.Headers["X-TenantName"].ToString()?.Trim();
            var headerStore = Request?.Headers["X-StoreCode"].ToString()?.Trim();

            if (!string.IsNullOrWhiteSpace(claimTenant)
                && !string.Equals(claimTenant, resolvedTenantName, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized tenant access.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(claimStore)
                && !string.Equals(claimStore, resolvedStoreCode, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized store access.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(headerTenant)
                && !string.Equals(headerTenant, resolvedTenantName, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Tenant scope mismatch.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(headerStore)
                && !string.Equals(headerStore, resolvedStoreCode, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Store scope mismatch.";
                return false;
            }

            resolvedTenantName = !string.IsNullOrWhiteSpace(claimTenant) ? claimTenant : resolvedTenantName;
            resolvedStoreCode = !string.IsNullOrWhiteSpace(claimStore) ? claimStore : resolvedStoreCode;

            validationError = null;
            return true;
        }

        private bool TryResolveAuthenticatedTenantStoreScope(out string resolvedTenantName, out string resolvedStoreCode, out string validationError)
        {
            resolvedStoreCode = null;
            resolvedTenantName = User?.FindFirst("tenantName")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(resolvedTenantName))
            {
                resolvedTenantName = User?.FindFirst("email")?.Value?.Trim();
            }

            if (string.IsNullOrWhiteSpace(resolvedTenantName))
            {
                resolvedTenantName = User?.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value?.Trim();
            }

            var claimStoreCode = User?.FindFirst("storeCode")?.Value?.Trim();
            var claimStoreCodes = User?.FindFirst("storeCodes")?.Value;
            var allowedStores = (claimStoreCodes ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x?.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var headerTenant = Request?.Headers["X-TenantName"].ToString()?.Trim();
            var headerStore = Request?.Headers["X-StoreCode"].ToString()?.Trim();

            if (string.IsNullOrWhiteSpace(resolvedTenantName) || allowedStores.Count == 0)
            {
                validationError = "Tenant/store scope claims are required for this operation.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(claimStoreCode)
                && !allowedStores.Contains(claimStoreCode, StringComparer.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized store access.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(headerTenant)
                && !string.Equals(headerTenant, resolvedTenantName, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Tenant scope mismatch.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(headerStore)
                && !string.IsNullOrWhiteSpace(claimStoreCode)
                && !string.Equals(headerStore, claimStoreCode, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Store scope mismatch.";
                return false;
            }

            var resolvedStore = !string.IsNullOrWhiteSpace(headerStore)
                ? headerStore
                : !string.IsNullOrWhiteSpace(claimStoreCode)
                    ? claimStoreCode
                    : allowedStores.Count == 1
                        ? allowedStores[0]
                        : null;

            if (string.IsNullOrWhiteSpace(resolvedStore))
            {
                validationError = "Unable to determine active store scope. Specify X-StoreCode for one authorized store.";
                return false;
            }

            if (!allowedStores.Contains(resolvedStore, StringComparer.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized store access.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(headerStore)
                && !string.Equals(headerStore, resolvedStore, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Store scope mismatch.";
                return false;
            }

            resolvedStoreCode = resolvedStore;

            validationError = null;
            return true;
        }

        [HttpGet(nameof(GetPaymentSettings))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<PaymentSettingsDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetPaymentSettings(string tenantName, string storeCode)
        {
            var paymentSettingsResult = await _customer.GetPaymentSettings(tenantName, storeCode);
            return StatusCode((int)paymentSettingsResult.StatusCode, paymentSettingsResult.ResultSet);
        }

        [HttpPost(nameof(SavePaymentSettings))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SavePaymentSettings([FromBody] PaymentSettingsDto paymentSettingsDto)
        {
            if (paymentSettingsDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var paymentSettingsResult = await _customer.SavePaymentSettings(paymentSettingsDto);
            return StatusCode((int)paymentSettingsResult.StatusCode, paymentSettingsResult.ResultSet);
        }

        [HttpPost(nameof(CreateLaundryInvoicePaymentOrder))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CreateLaundryInvoicePaymentOrderResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> CreateLaundryInvoicePaymentOrder([FromBody] CreateLaundryInvoicePaymentOrderRequestDto request)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveAuthenticatedPaymentScope(out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.CreateLaundryInvoicePaymentOrder(scopedTenantName, scopedStoreCode, request);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(ConfirmLaundryInvoicePayment))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<LaundryOrderDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> ConfirmLaundryInvoicePayment([FromBody] ConfirmLaundryInvoicePaymentRequestDto request)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveAuthenticatedPaymentScope(out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.ConfirmLaundryInvoicePayment(scopedTenantName, scopedStoreCode, request);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [AllowAnonymous]
        [HttpPost(nameof(ReceivePaymentWebhook))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> ReceivePaymentWebhook([FromQuery] string provider = null, [FromQuery(Name = "ref")] string referenceToken = null)
        {
            Request.EnableBuffering();
            string rawBody;
            using (var reader = new StreamReader(Request.Body, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
            {
                rawBody = await reader.ReadToEndAsync();
                Request.Body.Position = 0;
            }

            var signature = Request?.Headers["X-Razorpay-Signature"].ToString();
            var result = await _customer.ReceivePaymentWebhook(provider, referenceToken, signature, rawBody);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpGet(nameof(GetTenantIntegrationSettings))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<List<TenantIntegrationSettingsDto>>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetTenantIntegrationSettings(string tenantName, string storeCode, string category = null)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (!TryResolvePricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.GetTenantIntegrationSettings(scopedTenantName, scopedStoreCode, category);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(SaveTenantIntegrationSettings))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SaveTenantIntegrationSettings([FromBody] TenantIntegrationSettingsDto integrationDto)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (integrationDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolvePricingScope(integrationDto.TenantName, integrationDto.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            integrationDto.TenantName = scopedTenantName;
            integrationDto.StoreCode = scopedStoreCode;

            var result = await _customer.SaveTenantIntegrationSettings(integrationDto);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(SetTenantIntegrationEnabled))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SetTenantIntegrationEnabled([FromBody] TenantIntegrationToggleRequestDto request)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var tenantName = request.TenantName;
            var storeCode = request.StoreCode;
            if (!TryResolvePricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.SetTenantIntegrationEnabled(scopedTenantName, scopedStoreCode, request.Category, request.ProviderKey, request.IsEnabled);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(TestTenantIntegration))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> TestTenantIntegration([FromBody] TenantIntegrationTestRequestDto request)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var tenantName = request.TenantName;
            var storeCode = request.StoreCode;
            if (!TryResolvePricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.TestTenantIntegration(scopedTenantName, scopedStoreCode, request.Category, request.ProviderKey);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(SendTenantIntegrationTestEmail))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SendTenantIntegrationTestEmail([FromBody] TenantIntegrationSendTestEmailRequestDto request)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var tenantName = request.TenantName;
            var storeCode = request.StoreCode;
            if (!TryResolvePricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.SendTenantIntegrationTestEmail(
                scopedTenantName,
                scopedStoreCode,
                request.Category,
                request.ProviderKey,
                request.RecipientEmail);

            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(SendTenantIntegrationOrderBillEmail))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SendTenantIntegrationOrderBillEmail([FromBody] TenantIntegrationOrderBillEmailRequestDto request)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var tenantName = request.TenantName;
            var storeCode = request.StoreCode;
            if (!TryResolvePricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            request.TenantName = scopedTenantName;
            request.StoreCode = scopedStoreCode;

            var result = await _customer.SendTenantIntegrationOrderBillEmail(request);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(RevealTenantIntegrationWebhookSecretOnce))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<TenantIntegrationRevealWebhookSecretResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status403Forbidden, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> RevealTenantIntegrationWebhookSecretOnce([FromBody] TenantIntegrationRevealWebhookSecretRequestDto request)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!IsTenantStoreAdminUser())
            {
                return StatusCode(StatusCodes.Status403Forbidden, "Only tenant/store administrators can reveal webhook secrets.");
            }

            var tenantName = request.TenantName;
            var storeCode = request.StoreCode;
            if (!TryResolveSensitiveTenantStoreScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            var providerKey = string.IsNullOrWhiteSpace(request.ProviderKey) ? "razorpay" : request.ProviderKey;
            try
            {
                var result = await _customer.RevealTenantIntegrationWebhookSecretOnce(
                    scopedTenantName,
                    scopedStoreCode,
                    IntegrationConstants.Category.Payments,
                    providerKey);

                return StatusCode((int)result.StatusCode, result.ResultSet);
            }
            catch
            {
                return StatusCode(StatusCodes.Status500InternalServerError, "Unable to process webhook secret reveal request at this time.");
            }
        }

        [HttpPost(nameof(RotateTenantIntegrationWebhookSecret))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status403Forbidden, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> RotateTenantIntegrationWebhookSecret([FromBody] TenantIntegrationRotateWebhookSecretRequestDto request)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!IsTenantStoreAdminUser())
            {
                return StatusCode(StatusCodes.Status403Forbidden, "Only tenant/store administrators can rotate webhook secrets.");
            }

            var tenantName = request.TenantName;
            var storeCode = request.StoreCode;
            if (!TryResolveSensitiveTenantStoreScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            var providerKey = string.IsNullOrWhiteSpace(request.ProviderKey) ? "razorpay" : request.ProviderKey;
            try
            {
                var result = await _customer.RotateTenantIntegrationWebhookSecret(
                    scopedTenantName,
                    scopedStoreCode,
                    IntegrationConstants.Category.Payments,
                    providerKey);

                return StatusCode((int)result.StatusCode, result.ResultSet);
            }
            catch
            {
                return StatusCode(StatusCodes.Status500InternalServerError, "Unable to process webhook secret rotation request at this time.");
            }
        }

        [HttpGet(nameof(GetTaxInvoiceSettings))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<TaxInvoiceSettingsDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetTaxInvoiceSettings(string tenantName, string storeCode)
        {
            var taxInvoiceSettingsResult = await _customer.GetTaxInvoiceSettings(tenantName, storeCode);
            return StatusCode((int)taxInvoiceSettingsResult.StatusCode, taxInvoiceSettingsResult.ResultSet);
        }

        [HttpPost(nameof(SaveTaxInvoiceSettings))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SaveTaxInvoiceSettings([FromBody] TaxInvoiceSettingsDto taxInvoiceSettingsDto)
        {
            if (taxInvoiceSettingsDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var taxInvoiceSettingsResult = await _customer.SaveTaxInvoiceSettings(taxInvoiceSettingsDto);
            return StatusCode((int)taxInvoiceSettingsResult.StatusCode, taxInvoiceSettingsResult.ResultSet);
        }

        [HttpGet(nameof(GetTaxConfiguration))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<TaxConfigurationDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetTaxConfiguration(string tenantName, string storeCode)
        {
            if (!TryResolveStrictPricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            var result = await _customer.GetTaxConfiguration(scopedTenantName, scopedStoreCode);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(UpsertTaxConfiguration))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<TaxConfigurationDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> UpsertTaxConfiguration([FromBody] TaxConfigurationUpsertRequestDto request)
        {
            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveStrictPricingScope(request.TenantName, request.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            request.TenantName = scopedTenantName;
            request.StoreCode = scopedStoreCode;

            var result = await _customer.UpsertTaxConfiguration(request);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(AddTaxInvoiceComponent))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<TaxInvoiceComponentDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> AddTaxInvoiceComponent([FromBody] TaxInvoiceComponentUpsertRequestDto request)
        {
            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveStrictPricingScope(request.TenantName, request.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            request.TenantName = scopedTenantName;
            request.StoreCode = scopedStoreCode;

            var result = await _customer.AddTaxInvoiceComponent(request);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPut(nameof(UpdateTaxInvoiceComponent))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<TaxInvoiceComponentDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> UpdateTaxInvoiceComponent([FromBody] TaxInvoiceComponentUpsertRequestDto request)
        {
            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveStrictPricingScope(request.TenantName, request.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            request.TenantName = scopedTenantName;
            request.StoreCode = scopedStoreCode;

            var result = await _customer.UpdateTaxInvoiceComponent(request);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(DeactivateTaxInvoiceComponent))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<TaxInvoiceComponentDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> DeactivateTaxInvoiceComponent([FromBody] TaxInvoiceComponentDeactivateRequestDto request)
        {
            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveStrictPricingScope(request.TenantName, request.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            request.TenantName = scopedTenantName;
            request.StoreCode = scopedStoreCode;

            var result = await _customer.DeactivateTaxInvoiceComponent(request);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpGet(nameof(ResolveTaxMode))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<TaxModeResolutionDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> ResolveTaxMode(string tenantName, string storeCode)
        {
            if (!TryResolveStrictPricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            var result = await _customer.ResolveTaxMode(scopedTenantName, scopedStoreCode);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpGet(nameof(GetWorkflowStatusSettings))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<WorkflowStatusSettingsDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetWorkflowStatusSettings(string tenantName, string storeCode)
        {
            var workflowStatusResult = await _customer.GetWorkflowStatusSettings(tenantName, storeCode);
            return StatusCode((int)workflowStatusResult.StatusCode, workflowStatusResult.ResultSet);
        }

        [HttpPost(nameof(SaveWorkflowStatusSettings))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SaveWorkflowStatusSettings([FromBody] WorkflowStatusSettingsDto workflowStatusSettingsDto)
        {
            if (workflowStatusSettingsDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var workflowStatusResult = await _customer.SaveWorkflowStatusSettings(workflowStatusSettingsDto);
            return StatusCode((int)workflowStatusResult.StatusCode, workflowStatusResult.ResultSet);
        }

        [HttpGet(nameof(GetBarcodeTagSettings))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<BarcodeTagSettingsDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetBarcodeTagSettings(string tenantName, string storeCode)
        {
            var barcodeTagResult = await _customer.GetBarcodeTagSettings(tenantName, storeCode);
            return StatusCode((int)barcodeTagResult.StatusCode, barcodeTagResult.ResultSet);
        }

        [HttpPost(nameof(SaveBarcodeTagSettings))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SaveBarcodeTagSettings([FromBody] BarcodeTagSettingsDto barcodeTagSettingsDto)
        {
            if (barcodeTagSettingsDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var barcodeTagResult = await _customer.SaveBarcodeTagSettings(barcodeTagSettingsDto);
            return StatusCode((int)barcodeTagResult.StatusCode, barcodeTagResult.ResultSet);
        }

        [HttpPost(nameof(SaveCustomerAdvance))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SaveCustomerAdvance([FromBody] CustomerAdvanceDto advanceDto)
        {
            if (advanceDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var advanceResult = await _customer.SaveCustomerAdvance(advanceDto);
            return StatusCode((int)advanceResult.StatusCode, advanceResult.ResultSet);
        }

        [HttpGet(nameof(GetCustomerAdvances))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerAdvanceResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetCustomerAdvances(string tenantName, string storeCode, string custCode)
        {
            var advanceResult = await _customer.GetCustomerAdvances(tenantName, storeCode, custCode);
            return StatusCode((int)advanceResult.StatusCode, advanceResult.ResultSet);
        }

        [HttpPost(nameof(CreateLaundryOrder))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<LaundryOrderDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> CreateLaundryOrder([FromBody] LaundryOrderDto orderDto)
        {
            if (orderDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveAuthenticatedTenantStoreScope(out var resolvedTenantName, out var resolvedStoreCode, out var validationError))
            {
                return BadRequest(validationError);
            }

            orderDto.TenantName = resolvedTenantName;
            orderDto.StoreCode = resolvedStoreCode;

            var orderResult = await _customer.CreateLaundryOrder(orderDto);
            return StatusCode((int)orderResult.StatusCode, orderResult.ResultSet);
        }

        [HttpGet(nameof(GetCustomerOrderHistory))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerOrderHistoryResponseDto>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status404NotFound, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetCustomerOrderHistory(
            string tenantName,
            string storeCode,
            string custCode,
            int page = 1,
            int pageSize = 10,
            string status = null,
            string searchText = null,
            DateOnly? fromDate = null,
            DateOnly? toDate = null,
            string timeZoneIana = null,
            CancellationToken cancellationToken = default)
        {
            if (!TryResolveStrictPricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError, allowSuperAdmin: true))
            {
                return BadRequest(scopeValidationError);
            }

            var validatedCustCode = custCode?.Trim();
            if (string.IsNullOrWhiteSpace(validatedCustCode))
            {
                return BadRequest("Customer code is required.");
            }

            if (!await _customer.IsCustomerInScopeAsync(scopedTenantName, scopedStoreCode, validatedCustCode))
            {
                return NotFound("Customer was not found in the requested store.");
            }

            if (_storeConfigurationProvider == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, "Store timezone configuration is unavailable.");
            }

            string trustedTimeZoneIana;
            try
            {
                var configurationJson = await _storeConfigurationProvider.GetConfigurationJsonAsync(
                    scopedTenantName,
                    scopedStoreCode,
                    cancellationToken);

                if (!TryGetValidTimeZoneIana(configurationJson, out trustedTimeZoneIana))
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, "Store timezone configuration is invalid.");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, "Store timezone configuration is unavailable.");
            }

            var historyResult = await _customer.GetCustomerOrderHistory(
                scopedTenantName,
                scopedStoreCode,
                validatedCustCode,
                page,
                pageSize,
                status,
                searchText,
                fromDate,
                toDate,
                trustedTimeZoneIana);

            return StatusCode((int)historyResult.StatusCode, historyResult.ResultSet);
        }

        [HttpGet(nameof(GetStoreOrderMetrics))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<StoreOrderMetricsDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetStoreOrderMetrics(string tenantName, string storeCode, DateTime? todayStartUtc = null, DateTime? tomorrowStartUtc = null)
        {
            if (!TryResolveStrictPricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var metricsResult = await _customer.GetStoreOrderMetrics(scopedTenantName, scopedStoreCode, todayStartUtc, tomorrowStartUtc);
            return StatusCode((int)metricsResult.StatusCode, metricsResult.ResultSet);
        }

        [HttpGet(nameof(GetLaundryOrders))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<LaundryOrderResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetLaundryOrders(string tenantName, string storeCode, string custCode)
        {
            if (!TryResolveStrictPricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError, allowSuperAdmin: true))
            {
                return BadRequest(scopeValidationError);
            }

            var orderResult = await _customer.GetLaundryOrders(scopedTenantName, scopedStoreCode, custCode);
            return StatusCode((int)orderResult.StatusCode, orderResult.ResultSet);
        }

        [HttpGet(nameof(GetStoreLaundryOrders))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<LaundryOrderResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetStoreLaundryOrders(string tenantName, string storeCode, string status = null, string searchText = null)
        {
            if (!TryResolveStrictPricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError, allowSuperAdmin: true))
            {
                return BadRequest(scopeValidationError);
            }

            var orderResult = await _customer.GetStoreLaundryOrders(scopedTenantName, scopedStoreCode, status, searchText);
            return StatusCode((int)orderResult.StatusCode, orderResult.ResultSet);
        }

        [HttpGet(nameof(GetLaundryOrderTaxLines))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<LaundryOrderTaxLinesResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetLaundryOrderTaxLines(string tenantName, string storeCode, string orderNo)
        {
            if (!TryResolveStrictPricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            var orderResult = await _customer.GetLaundryOrderTaxLines(scopedTenantName, scopedStoreCode, orderNo);
            return StatusCode((int)orderResult.StatusCode, orderResult.ResultSet);
        }

        [HttpPost(nameof(UpdateLaundryOrderStatus))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> UpdateLaundryOrderStatus(string tenantName, string storeCode, string orderNo, string status)
        {
            var orderResult = await _customer.UpdateLaundryOrderStatus(tenantName, storeCode, orderNo, status);
            return StatusCode((int)orderResult.StatusCode, orderResult.ResultSet);
        }

        [HttpPost(nameof(SettleLaundryOrderPayment))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<LaundryOrderDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SettleLaundryOrderPayment(string tenantName, string storeCode, string orderNo, decimal paidAmount, string paymentMode = null, string notes = null)
        {
            var orderResult = await _customer.SettleLaundryOrderPayment(tenantName, storeCode, orderNo, paidAmount, paymentMode, notes);
            return StatusCode((int)orderResult.StatusCode, orderResult.ResultSet);
        }

        [HttpGet(nameof(GetLaundryDeliveryStatus))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<LaundryDeliveryStatusResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetLaundryDeliveryStatus(string tenantName, string storeCode)
        {
            var result = await _customer.GetLaundryDeliveryStatus(tenantName, storeCode);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(SaveLaundryItemPrice))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SaveLaundryItemPrice([FromBody] LaundryItemPriceDto itemPriceDto)
        {
            if (itemPriceDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveTenantStoreScope(itemPriceDto.TenantName, itemPriceDto.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            itemPriceDto.TenantName = scopedTenantName;
            itemPriceDto.StoreCode = scopedStoreCode;

            var result = await _customer.SaveLaundryItemPrice(itemPriceDto);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(DeactivateLaundryItemPrice))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> DeactivateLaundryItemPrice([FromBody] LaundryItemPriceDto itemPriceDto)
        {
            if (itemPriceDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveTenantStoreScope(itemPriceDto.TenantName, itemPriceDto.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.DeactivateLaundryItemPrice(
                scopedTenantName,
                scopedStoreCode,
                itemPriceDto.ServiceType,
                itemPriceDto.Category,
                itemPriceDto.ItemName);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(ReactivateLaundryItemPrice))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> ReactivateLaundryItemPrice([FromBody] LaundryItemPriceDto itemPriceDto)
        {
            if (itemPriceDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveTenantStoreScope(itemPriceDto.TenantName, itemPriceDto.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.ReactivateLaundryItemPrice(
                scopedTenantName,
                scopedStoreCode,
                itemPriceDto.ServiceType,
                itemPriceDto.Category,
                itemPriceDto.ItemName);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpGet(nameof(GetLaundryItemPrices))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<LaundryItemPriceDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetLaundryItemPrices(string tenantName, string storeCode, bool includeInactive = false)
        {
            if (!TryResolveTenantStoreScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.GetLaundryItemPrices(scopedTenantName, scopedStoreCode, includeInactive);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(ImportDefaultLaundryItemPrices))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> ImportDefaultLaundryItemPrices(string tenantName, string storeCode, bool overwriteExisting = false)
        {
            if (!TryResolveTenantStoreScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.ImportDefaultLaundryItemPrices(scopedTenantName, scopedStoreCode, overwriteExisting);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        private bool TryResolveTenantStoreScope(string requestedTenantName, string requestedStoreCode, out string resolvedTenantName, out string resolvedStoreCode, out string validationError)
        {
            resolvedTenantName = requestedTenantName?.Trim();
            resolvedStoreCode = requestedStoreCode?.Trim();

            if (string.IsNullOrWhiteSpace(resolvedTenantName) || string.IsNullOrWhiteSpace(resolvedStoreCode))
            {
                validationError = "Invalid data for this operation.";
                return false;
            }

            var claimTenant = User?.FindFirst("tenantName")?.Value?.Trim();
            var claimStore = User?.FindFirst("storeCode")?.Value?.Trim();

            if (!string.IsNullOrWhiteSpace(claimTenant)
                && !string.Equals(claimTenant, resolvedTenantName, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized tenant access.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(claimStore)
                && !string.Equals(claimStore, resolvedStoreCode, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized store access.";
                return false;
            }

            resolvedTenantName = !string.IsNullOrWhiteSpace(claimTenant) ? claimTenant : resolvedTenantName;
            resolvedStoreCode = !string.IsNullOrWhiteSpace(claimStore) ? claimStore : resolvedStoreCode;

            validationError = null;
            return true;
        }

        private static bool TryGetValidTimeZoneIana(string configurationJson, out string timeZoneIana)
        {
            timeZoneIana = null;
            if (string.IsNullOrWhiteSpace(configurationJson))
            {
                return false;
            }

            try
            {
                using var document = JsonDocument.Parse(configurationJson);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (!string.Equals(property.Name, "TimeZoneIana", StringComparison.OrdinalIgnoreCase)
                        || property.Value.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var candidate = property.Value.GetString()?.Trim();
                    if (string.IsNullOrWhiteSpace(candidate))
                    {
                        return false;
                    }

                    _ = TimeZoneInfo.FindSystemTimeZoneById(candidate);
                    timeZoneIana = candidate;
                    return true;
                }
            }
            catch (JsonException)
            {
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }

            return false;
        }

        private bool TryResolveStrictPricingScope(string requestedTenantName, string requestedStoreCode, out string resolvedTenantName, out string resolvedStoreCode, out string validationError, bool allowSuperAdmin = false)
        {
            resolvedTenantName = requestedTenantName?.Trim();
            resolvedStoreCode = requestedStoreCode?.Trim();

            if (string.IsNullOrWhiteSpace(resolvedTenantName) || string.IsNullOrWhiteSpace(resolvedStoreCode))
            {
                validationError = "Tenant and store are required.";
                return false;
            }

            if (allowSuperAdmin && User?.IsInRole("SuperAdmin") == true)
            {
                validationError = null;
                return true;
            }

            var claimTenant = User?.FindFirst("tenantName")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(claimTenant))
            {
                claimTenant = User?.FindFirst("email")?.Value?.Trim();
            }

            if (string.IsNullOrWhiteSpace(claimTenant))
            {
                claimTenant = User?.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value?.Trim();
            }

            var claimStoreCodes = User?.FindFirst("storeCodes")?.Value;
            var allowedStores = (claimStoreCodes ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x?.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var headerTenant = Request?.Headers["X-TenantName"].ToString()?.Trim();
            var headerStore = Request?.Headers["X-StoreCode"].ToString()?.Trim();

            if (string.IsNullOrWhiteSpace(claimTenant) || allowedStores.Count == 0)
            {
                validationError = "Tenant/store scope claims are required for this operation.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(resolvedTenantName) || string.IsNullOrWhiteSpace(resolvedStoreCode))
            {
                validationError = "Tenant and store are required.";
                return false;
            }

            if (!string.Equals(claimTenant, resolvedTenantName, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized tenant access.";
                return false;
            }

            if (!allowedStores.Contains(resolvedStoreCode, StringComparer.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized store access.";
                return false;
            }

            resolvedTenantName = claimTenant;

            if (!string.IsNullOrWhiteSpace(headerTenant)
                && !string.Equals(headerTenant, resolvedTenantName, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Tenant scope mismatch.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(headerStore)
                && !string.Equals(headerStore, resolvedStoreCode, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Store scope mismatch.";
                return false;
            }

            validationError = null;
            return true;
        }

        private bool IsTenantStoreAdminUser()
        {
            var role = User?.FindFirst("http://schemas.microsoft.com/ws/2008/06/identity/claims/role")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(role))
            {
                role = User?.FindFirst("role")?.Value?.Trim();
            }

            if (string.IsNullOrWhiteSpace(role))
            {
                return false;
            }

            return role.Equals("Admin", StringComparison.OrdinalIgnoreCase)
                || role.Equals("TenantAdmin", StringComparison.OrdinalIgnoreCase)
                || role.Equals("StoreAdmin", StringComparison.OrdinalIgnoreCase)
                || role.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase);
        }

        private bool TryResolveSensitiveTenantStoreScope(string requestedTenantName, string requestedStoreCode, out string resolvedTenantName, out string resolvedStoreCode, out string validationError)
        {
            resolvedTenantName = null;
            resolvedStoreCode = null;
            var headerTenant = Request?.Headers["X-TenantName"].ToString()?.Trim();
            var headerStore = Request?.Headers["X-StoreCode"].ToString()?.Trim();
            var requestedTenant = requestedTenantName?.Trim();
            var requestedStore = requestedStoreCode?.Trim();

            var claimTenant = User?.FindFirst("email")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(claimTenant))
            {
                claimTenant = User?.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value?.Trim();
            }

            var claimStoreCodes = User?.FindFirst("storeCodes")?.Value;
            var allowedStores = (claimStoreCodes ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x?.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (string.IsNullOrWhiteSpace(claimTenant) || allowedStores.Count == 0)
            {
                validationError = "Tenant/store scope claims are required for this operation.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(requestedTenant) || string.IsNullOrWhiteSpace(requestedStore))
            {
                validationError = "Tenant/store scope claims are required for this operation.";
                return false;
            }

            if (!string.Equals(requestedTenant, claimTenant, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized tenant access.";
                return false;
            }

            if (!allowedStores.Contains(requestedStore, StringComparer.OrdinalIgnoreCase))
            {
                validationError = "Unauthorized store access.";
                return false;
            }

            resolvedTenantName = requestedTenant;
            resolvedStoreCode = requestedStore;

            if (!string.IsNullOrWhiteSpace(headerTenant)
                && !string.Equals(headerTenant, requestedTenant, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Tenant scope mismatch.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(headerStore)
                && !string.Equals(headerStore, requestedStore, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Store scope mismatch.";
                return false;
            }

            validationError = null;
            return true;
        }

        private bool TryResolveAuthenticatedPaymentScope(out string resolvedTenantName, out string resolvedStoreCode, out string validationError)
        {
            resolvedTenantName = User?.FindFirst("tenantName")?.Value?.Trim();
            resolvedStoreCode = User?.FindFirst("storeCode")?.Value?.Trim();
            var headerTenant = Request?.Headers["X-TenantName"].ToString()?.Trim();
            var headerStore = Request?.Headers["X-StoreCode"].ToString()?.Trim();

            if (!string.IsNullOrWhiteSpace(resolvedTenantName)
                && !string.IsNullOrWhiteSpace(headerTenant)
                && !string.Equals(resolvedTenantName, headerTenant, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Tenant scope mismatch.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(resolvedStoreCode)
                && !string.IsNullOrWhiteSpace(headerStore)
                && !string.Equals(resolvedStoreCode, headerStore, StringComparison.OrdinalIgnoreCase))
            {
                validationError = "Store scope mismatch.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(resolvedTenantName))
            {
                resolvedTenantName = headerTenant;
            }

            if (string.IsNullOrWhiteSpace(resolvedStoreCode))
            {
                resolvedStoreCode = headerStore;
            }

            if (string.IsNullOrWhiteSpace(resolvedTenantName) || string.IsNullOrWhiteSpace(resolvedStoreCode))
            {
                validationError = "Invalid data for this operation.";
                return false;
            }

            validationError = null;
            return true;
        }

        [HttpPost(nameof(SaveTopUpServiceMaster))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<SaveTopUpServiceMasterResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SaveTopUpServiceMaster([FromBody] SaveTopUpServiceMasterRequestDto request)
        {
            if (request?.TopUpService == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var requestedTenant = string.IsNullOrWhiteSpace(request.TenantName)
                ? request.TopUpService.TenantName
                : request.TenantName;
            var requestedStore = string.IsNullOrWhiteSpace(request.StoreCode)
                ? request.TopUpService.StoreCode
                : request.StoreCode;

            if (!TryResolveStrictPricingScope(requestedTenant, requestedStore, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            request.TenantName = scopedTenantName;
            request.StoreCode = scopedStoreCode;
            request.TopUpService.TenantName = scopedTenantName;
            request.TopUpService.StoreCode = scopedStoreCode;
            if (request.TopUpService.Applicability != null)
            {
                foreach (var row in request.TopUpService.Applicability)
                {
                    if (row == null)
                    {
                        continue;
                    }

                    row.TenantName = scopedTenantName;
                    row.StoreCode = scopedStoreCode;
                }
            }

            var result = await _customer.SaveTopUpServiceMaster(request);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpGet(nameof(GetTopUpServiceMasters))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<GetTopUpServiceMastersResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetTopUpServiceMasters(string tenantName, string storeCode, bool includeInactive = false)
        {
            if (!TryResolveStrictPricingScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            var result = await _customer.GetTopUpServiceMasters(scopedTenantName, scopedStoreCode, includeInactive);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(SetTopUpServiceStatus))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<SetTopUpServiceStatusResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SetTopUpServiceStatus([FromBody] SetTopUpServiceStatusRequestDto request)
        {
            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveStrictPricingScope(request.TenantName, request.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            request.TenantName = scopedTenantName;
            request.StoreCode = scopedStoreCode;

            var result = await _customer.SetTopUpServiceStatus(request);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(GetApplicableTopUps))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<GetApplicableTopUpsResponseDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetApplicableTopUps([FromBody] GetApplicableTopUpsRequestDto request)
        {
            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveStrictPricingScope(request.TenantName, request.StoreCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return StatusCode(StatusCodes.Status403Forbidden, scopeValidationError);
            }

            request.TenantName = scopedTenantName;
            request.StoreCode = scopedStoreCode;

            var result = await _customer.GetApplicableTopUps(request);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(SaveStoreServiceMaster))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SaveStoreServiceMaster([FromBody] StoreServiceMasterDto masterDto)
        {
            if (masterDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var result = await _customer.SaveStoreServiceMaster(masterDto);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(SetStoreServiceMasterStatus))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SetStoreServiceMasterStatus([FromBody] StoreServiceMasterDto masterDto)
        {
            if (masterDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var result = await _customer.SetStoreServiceMasterStatus(
                masterDto.TenantName,
                masterDto.StoreCode,
                masterDto.MasterType,
                masterDto.Name,
                masterDto.IsActive);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpGet(nameof(GetStoreServiceMasters))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<StoreServiceMasterDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetStoreServiceMasters(string tenantName, string storeCode, bool includeInactive = false)
        {
            var result = await _customer.GetStoreServiceMasters(tenantName, storeCode, includeInactive);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(SaveStoreItemMaster))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SaveStoreItemMaster([FromBody] StoreItemMasterDto itemDto)
        {
            if (itemDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var result = await _customer.SaveStoreItemMaster(itemDto);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(SetStoreItemMasterStatus))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> SetStoreItemMasterStatus([FromBody] StoreItemMasterDto itemDto)
        {
            if (itemDto == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            var result = await _customer.SetStoreItemMasterStatus(
                itemDto.TenantName,
                itemDto.StoreCode,
                itemDto.ServiceType,
                itemDto.Category,
                itemDto.ItemName,
                itemDto.IsActive);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpGet(nameof(GetStoreItemMasters))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<StoreItemMasterDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetStoreItemMasters(string tenantName, string storeCode, bool includeInactive = false)
        {
            if (!TryResolveTenantStoreScope(tenantName, storeCode, out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.GetStoreItemMasters(scopedTenantName, scopedStoreCode, includeInactive);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(UploadStoreItemImage))]
        [Consumes("multipart/form-data")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> UploadStoreItemImage([FromForm] int itemId, IFormFile imageFile)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (!TryResolveAuthenticatedTenantStoreScope(out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.UploadStoreItemImage(scopedTenantName, scopedStoreCode, itemId, imageFile);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpPost(nameof(RemoveStoreItemImage))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<CustomerIOResponse>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> RemoveStoreItemImage([FromBody] StoreItemImageActionRequestDto request)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (request == null)
            {
                return BadRequest("Invalid data for this operation.");
            }

            if (!TryResolveAuthenticatedTenantStoreScope(out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.RemoveStoreItemImage(scopedTenantName, scopedStoreCode, request.ItemId);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }

        [HttpGet(nameof(GetStoreItemImage))]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Result<StoreItemImageContentDto>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(Result<object>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(Result<object>))]
        public async Task<ActionResult> GetStoreItemImage(int itemId)
        {
            if (User?.Identity?.IsAuthenticated != true)
            {
                return Unauthorized("Unauthorized access.");
            }

            if (!TryResolveAuthenticatedTenantStoreScope(out var scopedTenantName, out var scopedStoreCode, out var scopeValidationError))
            {
                return BadRequest(scopeValidationError);
            }

            var result = await _customer.GetStoreItemImage(scopedTenantName, scopedStoreCode, itemId);
            return StatusCode((int)result.StatusCode, result.ResultSet);
        }
    }
}