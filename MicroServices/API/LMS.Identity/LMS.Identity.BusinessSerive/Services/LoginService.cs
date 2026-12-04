using LMS.Identity.BusinessSerive.Interfaces;
using LMS.Identity.BusinessSerive.Data;
using LMS.Identity.DTO.Entities;
using Microsoft.EntityFrameworkCore;
using LMS.Core.Repository.UnitOfWork;
using AutoMapper;
using LMS.Identity.DTO;
using System;
using System.Threading.Tasks;
using System.Threading;
using LMS.Identity.Utilities;
using System.Net;
using LMS.Identity.BusinessSerive.Common;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using MailKit.Security;
using MimeKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Storage;
using System.Transactions;
using System.Text.Json;
using System.Data;
using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using IdentityModelTokens = Microsoft.IdentityModel.Tokens;
using System.Text.RegularExpressions;

namespace LMS.Identity.BusinessSerive.Services
{
    public class LoginService : ILoginService
    {
        private const string FallbackTimeZoneIana = "Asia/Kolkata";
        private static readonly Regex DialingCodeRegex = new Regex("^\\+[1-9]\\d{0,6}$", RegexOptions.Compiled);

        // Prevent concurrent registration requests for the same email from creating
        // duplicate tenant records. SemaphoreSlim per-email serializes Register calls
        // for a given email address in-process.
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> _registrationLocks = new();
        private static readonly SemaphoreSlim _subscriptionPlanSeedLock = new(1, 1);

        private readonly IMapper _mapper;
        private readonly IUnitOfWork<IdentityDbContext> _unitOfWork;
        private readonly IMailConfiguration _mailConfiguration;
        private readonly string _mailSubject;
        private readonly string _mailFrom;
        private readonly ILogger<LoginService> _logger;
        private readonly IConfiguration _configuration;
        private readonly IRazorpayIntegrationService _razorpayIntegrationService;
        private readonly ITenantEmailService _tenantEmailService;

        public LoginService(IMailConfiguration mailConfiguration, IMapper mapper, IUnitOfWork<IdentityDbContext> unitOfWork, ILogger<LoginService> logger, IConfiguration configuration, IRazorpayIntegrationService razorpayIntegrationService, ITenantEmailService tenantEmailService)
        {
            _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
            _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
            _mailConfiguration = mailConfiguration;
            _mailFrom = _mail_configuration_safe(mailConfiguration);
            _mailSubject = _mail_configuration_subject(mailConfiguration);
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _configuration = configuration;
            _razorpayIntegrationService = razorpayIntegrationService ?? throw new ArgumentNullException(nameof(razorpayIntegrationService));
            _tenantEmailService = tenantEmailService ?? throw new ArgumentNullException(nameof(tenantEmailService));
        }

        // Small helpers to avoid potential null reference when reading mail config in ctor
        private static string _mail_configuration_safe(IMailConfiguration cfg) => cfg?.MailFrom ?? string.Empty;
        private static string _mail_configuration_subject(IMailConfiguration cfg) => cfg?.MailSubject ?? string.Empty;

        private static bool IsLegacySubject(string subject)
            => string.Equals((subject ?? string.Empty).Trim(), "Registration Status Report", StringComparison.OrdinalIgnoreCase)
               || string.Equals((subject ?? string.Empty).Trim(), "Registration Status Alert", StringComparison.OrdinalIgnoreCase);

        private static string NormalizeDialingCode(string dialingCode)
        {
            if (string.IsNullOrWhiteSpace(dialingCode))
            {
                return null;
            }

            var normalized = dialingCode.Trim().Replace(" ", string.Empty);
            if (!normalized.StartsWith("+", StringComparison.Ordinal))
            {
                normalized = "+" + normalized.TrimStart('0');
            }

            return normalized;
        }

        private static bool IsValidTimeZoneIana(string timeZoneIana)
        {
            if (string.IsNullOrWhiteSpace(timeZoneIana))
            {
                return false;
            }

            try
            {
                _ = TimeZoneInfo.FindSystemTimeZoneById(timeZoneIana.Trim());
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string ResolveEffectiveTimeZoneIana(TenantEntity tenant)
        {
            if (!string.IsNullOrWhiteSpace(tenant?.TimeZoneIana) && IsValidTimeZoneIana(tenant.TimeZoneIana))
            {
                return tenant.TimeZoneIana.Trim();
            }

            var profileTimeZone = CountryCurrencyMapping.Resolve(tenant?.CountryCode, tenant?.Country)?.TimeZoneIana;
            if (!string.IsNullOrWhiteSpace(profileTimeZone) && IsValidTimeZoneIana(profileTimeZone))
            {
                return profileTimeZone.Trim();
            }

            return FallbackTimeZoneIana;
        }

        internal static DateTime ConvertUtcToTenantLocal(DateTime utcDateTime, string timeZoneIana)
        {
            var utc = utcDateTime.Kind == DateTimeKind.Utc
                ? utcDateTime
                : DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc);

            var tz = IsValidTimeZoneIana(timeZoneIana)
                ? TimeZoneInfo.FindSystemTimeZoneById(timeZoneIana.Trim())
                : TimeZoneInfo.FindSystemTimeZoneById(FallbackTimeZoneIana);

            return TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        }

        internal static (DateTime UtcStart, DateTime UtcEndExclusive) ConvertTenantLocalDateRangeToUtc(DateOnly fromDate, DateOnly toDate, string timeZoneIana)
        {
            var tz = IsValidTimeZoneIana(timeZoneIana)
                ? TimeZoneInfo.FindSystemTimeZoneById(timeZoneIana.Trim())
                : TimeZoneInfo.FindSystemTimeZoneById(FallbackTimeZoneIana);

            var localStart = fromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var localEndExclusive = toDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

            var utcStart = TimeZoneInfo.ConvertTimeToUtc(localStart, tz);
            var utcEndExclusive = TimeZoneInfo.ConvertTimeToUtc(localEndExclusive, tz);
            return (utcStart, utcEndExclusive);
        }

        private (string Token, DateTime ExpiresAtUtc) GenerateAccessToken(
            string email,
            string userRole,
            string tenantId,
            IEnumerable<string> storeCodes,
            string tenantName = null,
            string subscriptionStatus = null,
            DateTime? trialEndUtc = null)
        {
            var issuer = GetJwtValue("Issuer")?.Trim();
            var audience = GetJwtValue("Audience")?.Trim();
            var signingKey = GetJwtValue("SigningKey");

            var expiryValue = GetJwtValue("ExpiryMinutes");

            if (string.IsNullOrWhiteSpace(issuer)
                || string.IsNullOrWhiteSpace(audience)
                || string.IsNullOrWhiteSpace(signingKey)
                || !int.TryParse(expiryValue, out var expiryMinutes)
                || expiryMinutes <= 0)
            {
                throw new InvalidOperationException("JWT settings are not configured correctly. Configure Jwt:Issuer, Jwt:Audience, Jwt:SigningKey and Jwt:ExpiryMinutes.");
            }

            var now = DateTime.UtcNow;
            var expiresAtUtc = now.AddMinutes(expiryMinutes);

            var claims = new List<Claim>
            {
                new Claim(JwtRegisteredClaimNames.Sub, email ?? string.Empty),
                new Claim(JwtRegisteredClaimNames.Email, email ?? string.Empty),
                new Claim(ClaimTypes.Name, email ?? string.Empty),
                new Claim(ClaimTypes.Role, string.IsNullOrWhiteSpace(userRole) ? "StoreUser" : userRole.Trim())
            };

            if (!string.IsNullOrWhiteSpace(tenantId))
            {
                claims.Add(new Claim("tenantId", tenantId.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(tenantName))
            {
                claims.Add(new Claim("tenantName", tenantName.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(subscriptionStatus))
            {
                claims.Add(new Claim("subscriptionStatus", subscriptionStatus.Trim()));
            }

            if (trialEndUtc.HasValue)
            {
                claims.Add(new Claim("trialEndUtc", trialEndUtc.Value.ToUniversalTime().ToString("O")));
            }

            var normalizedStores = (storeCodes ?? Enumerable.Empty<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (normalizedStores.Count > 0)
            {
                claims.Add(new Claim("storeCodes", string.Join(",", normalizedStores)));
            }

            var key = new IdentityModelTokens.SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
            var signingCredentials = new IdentityModelTokens.SigningCredentials(key, IdentityModelTokens.SecurityAlgorithms.HmacSha256);
            var jwtToken = new JwtSecurityToken(
                issuer: issuer,
                audience: audience,
                claims: claims,
                notBefore: now,
                expires: expiresAtUtc,
                signingCredentials: signingCredentials);

            return (new JwtSecurityTokenHandler().WriteToken(jwtToken), expiresAtUtc);
        }

        private string GetJwtValue(string name)
        {
            var envValue = Environment.GetEnvironmentVariable($"Jwt__{name}");
            if (!string.IsNullOrWhiteSpace(envValue))
            {
                return envValue;
            }

            return _configuration[$"Jwt:{name}"];
        }

        public async Task<ActionReturnType> Register(TenantDto tenantDto)
        {
            try
            {
                _logger?.LogInformation("Register called for Email={Email}, TenantName={TenantName}, NoOfStores={NoOfStores}", tenantDto?.Email, tenantDto?.TenantName, tenantDto?.NoOfStores);

                if (tenantDto == null)
                {
                    return ActionSet.ActionReturnType(HttpStatusCode.NoContent, new IOResponse { StatusCode = "204", TenantId = "", Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_ERROR_MESSAGE });
                }
                else if (tenantDto != null)
                {
                if (string.IsNullOrWhiteSpace(tenantDto.Email)
                    || string.IsNullOrWhiteSpace(tenantDto.TenantName)
                    || tenantDto.NoOfStores <= 0)
                {
                    return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                    {
                        StatusCode = "400",
                        TenantId = string.Empty,
                        Message = "Tenant name, email, and number of stores are required."
                    });
                }

                tenantDto.Email = tenantDto.Email.Trim();
                tenantDto.TenantName = tenantDto.TenantName.Trim();
                tenantDto.Country = tenantDto.Country?.Trim();
                tenantDto.CountryCode = tenantDto.CountryCode?.Trim()?.ToUpperInvariant();

                var profileByCode = CountryCurrencyMapping.GetDefaultForCountryCode(tenantDto.CountryCode);
                if (!string.IsNullOrWhiteSpace(tenantDto.CountryCode) && profileByCode == null)
                {
                    return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                    {
                        StatusCode = "400",
                        TenantId = string.Empty,
                        Message = $"Unsupported CountryCode '{tenantDto.CountryCode}'. Supported values: IN, US, GB, AE, DE, FR."
                    });
                }

                var countryProfile = profileByCode ?? CountryCurrencyMapping.GetDefaultForCountry(tenantDto.Country);

                if (countryProfile != null)
                {
                    tenantDto.CountryCode = countryProfile.CountryCode;
                    if (string.IsNullOrWhiteSpace(tenantDto.Country))
                    {
                        tenantDto.Country = countryProfile.CountryName;
                    }

                    tenantDto.TimeZoneIana = countryProfile.TimeZoneIana;
                    tenantDto.PhoneDialingCode = countryProfile.DialingCode;
                }

                // Serialize concurrent registrations for the same email so two
                // simultaneous requests cannot both create a tenant row. Hold the
                // lock through persistence and tenant-store creation.
                var normalizedEmailKey = tenantDto.Email.ToLowerInvariant();
                var sem = _registrationLocks.GetOrAdd(normalizedEmailKey, _ => new SemaphoreSlim(1, 1));
                await sem.WaitAsync();
                try
                {
                    var result = await _unitOfWork.DbContext.Tenants.FirstOrDefaultAsync(em => em.Email == tenantDto.Email);
                    if (result != null)
                    {
                        return ActionSet.ActionReturnType(HttpStatusCode.AlreadyReported, new IOResponse { StatusCode = "208", Message = IdentityValidationMessage.IDENTITY_DATAFOUND_ERROR_MESSAGE });
                    }

                var tenantData = _mapper.Map<TenantEntity>(tenantDto);
                var nowUtc = DateTime.UtcNow;
                // Assign TenantId early so tenant-level configuration can reference it atomically.
                var guid = Guid.NewGuid();
                var tenantid = Convert.ToString(guid);
                tenantData.TenantId = tenantid;
                tenantData.ModifiedDate = nowUtc;
                tenantData.CreatedDate = nowUtc;
                tenantData.PlanCode = "Standard";
                tenantData.TrialStartUtc = nowUtc;
                tenantData.TrialEndUtc = nowUtc.AddDays(45);
                tenantData.SubscriptionStatus = "TrialActive";
                tenantData.TimeZoneIana = !string.IsNullOrWhiteSpace(tenantDto.TimeZoneIana) && IsValidTimeZoneIana(tenantDto.TimeZoneIana)
                    ? tenantDto.TimeZoneIana.Trim()
                    : ResolveEffectiveTimeZoneIana(new TenantEntity { CountryCode = tenantDto.CountryCode, Country = tenantDto.Country });
                tenantData.PhoneDialingCode = NormalizeDialingCode(tenantDto.PhoneDialingCode);
                // New tenants stay pending until a super admin approves them.
                tenantData.ApprovalStatus = TenantApprovalStatus.Pending;

                // Build tenant-level configuration (StoreCode = empty) and persist it together with tenant to avoid partial state.
                // Build configuration JSON for tenant-level (StoreCode = empty). TenantName intentionally set to tenant email per API contract.
                // Normalize currency inputs from the incoming DTO so values provided by the UI are preserved.
                var providedCurrencyCode = tenantDto.CurrencyCode?.Trim();
                var providedCurrencySymbol = tenantDto.CurrencySymbol?.Trim();
                var providedCurrencyLocale = tenantDto.CurrencyLocale?.Trim();
                int? providedCurrencyDigits = tenantDto.CurrencyDecimalDigits;

                var defaultCfg = countryProfile;

                var configurationJson = Newtonsoft.Json.JsonConvert.SerializeObject(new
                {
                    TenantName = tenantDto.Email,
                    StoreCode = string.Empty,
                    CurrencyCode = string.IsNullOrWhiteSpace(providedCurrencyCode) ? defaultCfg?.CurrencyCode : providedCurrencyCode,
                    CurrencySymbol = string.IsNullOrWhiteSpace(providedCurrencySymbol) ? defaultCfg?.CurrencySymbol : providedCurrencySymbol,
                    CurrencyLocale = string.IsNullOrWhiteSpace(providedCurrencyLocale) ? defaultCfg?.CurrencyLocale : providedCurrencyLocale,
                    CurrencyDecimalDigits = providedCurrencyDigits ?? defaultCfg?.DecimalDigits,
                    CountryCode = tenantDto.CountryCode,
                    CountryName = tenantDto.Country,
                    TimeZoneIana = tenantData.TimeZoneIana,
                    DialingCode = tenantData.PhoneDialingCode,
                    TaxProfileCode = defaultCfg?.TaxProfileCode
                });

                // Add both tenant and tenant-level configuration and save in one transaction so failure leaves no partial state.
                _unitOfWork.DbContext.Tenants.Add(tenantData);
                var cfgEntity = new LMS.Identity.DTO.Entities.StoreConfigurationEntity
                {
                    TenantId = tenantData.TenantId,
                    StoreCode = string.Empty,
                    ConfigurationJson = configurationJson,
                    CurrencyCode = string.IsNullOrWhiteSpace(providedCurrencyCode) ? defaultCfg?.CurrencyCode : providedCurrencyCode,
                    CurrencySymbol = string.IsNullOrWhiteSpace(providedCurrencySymbol) ? defaultCfg?.CurrencySymbol : providedCurrencySymbol,
                    CurrencyLocale = string.IsNullOrWhiteSpace(providedCurrencyLocale) ? defaultCfg?.CurrencyLocale : providedCurrencyLocale,
                    CurrencyDecimalDigits = providedCurrencyDigits ?? defaultCfg?.DecimalDigits,
                    CreatedDate = DateTime.UtcNow,
                    ModifiedDate = DateTime.UtcNow,
                    CreatedBy = tenantDto.Email,
                    ModifiedBy = tenantDto.Email
                };
                _unitOfWork.DbContext.StoreConfigurations.Add(cfgEntity);
                // Persist tenant and tenant-level configuration immediately so
                // database-level unique constraint violations are detected here.
                try
                {
                    await _unitOfWork.SaveChangesAsync();
                }
                catch (DbUpdateException dbEx)
                {
                    // If this is a SQL Server duplicate-key error for the Tenants.Email
                    // unique index, return the existing 208 duplicate response.
                    if (IsSqlServerDuplicateKeyException(dbEx))
                    {
                        _logger?.LogWarning(dbEx, "Duplicate tenant detected while saving Tenant.Email={Email}", tenantDto?.Email);
                        // Detach any newly-added entities so the DbContext isn't left in a bad state.
                        try
                        {
                            var added = _unitOfWork.DbContext.ChangeTracker.Entries()
                                .Where(e => e.State == EntityState.Added)
                                .ToList();
                            foreach (var ent in added)
                            {
                                ent.State = EntityState.Detached;
                            }
                        }
                        catch (Exception detEx)
                        {
                            _logger?.LogWarning(detEx, "Failed to detach entries after duplicate key error for Email={Email}", tenantDto?.Email);
                        }

                        return ActionSet.ActionReturnType(HttpStatusCode.AlreadyReported, new IOResponse { StatusCode = "208", Message = IdentityValidationMessage.IDENTITY_DATAFOUND_ERROR_MESSAGE });
                    }

                    throw;
                }

                // Helper: determine whether a DbUpdateException was caused by a SQL Server
                // unique constraint violation on Tenants.Email. Checks SqlException numbers
                // 2627 (unique constraint) and 2601 (unique index) and looks for the Email
                // or IX_Tenants_Email text in the message when available.
                static bool IsSqlServerDuplicateKeyException(DbUpdateException ex)
                {
                    if (ex == null) return false;
                    // Inspect inner exceptions for SqlException
                    Exception inner = ex;
                    while (inner != null)
                    {
                        if (inner is SqlException sqlEx)
                        {
                            // SQL Server error numbers for unique constraint/index violations
                            if (sqlEx.Number == 2627 || sqlEx.Number == 2601)
                            {
                                // Best-effort: check if the message references the Tenants table or Email column
                                var msg = sqlEx.Message ?? string.Empty;
                                if (msg.IndexOf("Tenants", StringComparison.OrdinalIgnoreCase) >= 0
                                    || msg.IndexOf("IX_Tenants_Email", StringComparison.OrdinalIgnoreCase) >= 0
                                    || msg.IndexOf("Email", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    return true;
                                }
                                return true;
                            }
                        }

                        if (inner is DbException dbEx2)
                        {
                            // If other providers wrap SQL Server error, inspect message
                            var msg2 = dbEx2.Message ?? string.Empty;
                            if ((msg2.IndexOf("unique", StringComparison.OrdinalIgnoreCase) >= 0
                                 || msg2.IndexOf("duplicate", StringComparison.OrdinalIgnoreCase) >= 0)
                                 && msg2.IndexOf("Email", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                return true;
                            }
                        }

                        inner = inner.InnerException;
                    }

                    return false;
                }
            // Keep TenantStoreInfos.Status in sync with tenant approval state so the
            // approval and the store info status are persisted together atomically.
            var tenantStoreInfo = await GetTenantStoreByTenantIdAsync(tenantid);
            if (tenantStoreInfo != null)
            {
                // New tenant starts as Pending; only Approved tenants are Active.
                tenantStoreInfo.Status = tenantData.ApprovalStatus == TenantApprovalStatus.Approved
                    ? "Active"
                    : tenantData.ApprovalStatus == TenantApprovalStatus.Rejected
                        ? "InActive"
                        : tenantStoreInfo.Status;
            }

                try
                {
                    // Create tenant user/store info and start email delivery in background.
                    // Execute within the semaphore to avoid races that could produce
                    // duplicate TenantStoreInfos rows. Start CreateTenantUserInfoAsync
                    // synchronously here to ensure TenantStoreInfos rows are created
                    // before releasing the semaphore; any long-running email send is
                    // performed internally by SendEmailToRegisterTenantAsync which
                    // already logs failures and does not throw to callers.
                    await CreateTenantUserInfoAsync(tenantDto, tenantid);
                }
                catch (Exception ex)
                {
                    // If tenant store creation or email sending fails, log error but
                    // do not fail the registration. Email sending may be slow; errors
                    // are logged for diagnostics.
                    _logger?.LogError(ex, "CreateTenantUserInfoAsync failed for TenantId={TenantId}", tenantid);
                }

                var registrationMessage = IdentityValidationMessage.IDENTITY_INSERT_SUCCESS_MESSAGE;

                // Ensure tenant-level configuration StoreCode reflects an existing assigned store code
                // Do not generate a new code here; use the first assigned store code if present.
                // Reload the tenant store info and tenant-level configuration from the database
                // and update the existing persisted StoreConfiguration row with the first assigned store code.
                try
                {
                    _logger?.LogInformation("Fetching TenantStoreInfo for TenantId={TenantId}", tenantid);
                    // Check DB connectivity first to fail fast and produce useful logs
                    try
                    {
                        var canConnect = await _unitOfWork.DbContext.Database.CanConnectAsync();
                        _logger?.LogInformation("Database connectivity: {CanConnect}", canConnect);
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogWarning(ex, "Database connectivity check failed before fetching TenantStoreInfo for TenantId={TenantId}", tenantid);
                    }

                    // Use a short cancellation timeout to avoid hanging indefinitely while debugging
                    TenantStoreInfoEntity tenantStoreInfoAfter = null;
                    try
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                        tenantStoreInfoAfter = await _unitOfWork.DbContext.TenantStoreInfos
                            .AsNoTracking()
                            .FirstOrDefaultAsync(tsi => tsi.TenantId == tenantid, cts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        _logger?.LogWarning("Timeout while fetching TenantStoreInfo for TenantId={TenantId}", tenantid);
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogError(ex, "Error fetching TenantStoreInfo for TenantId={TenantId}", tenantid);
                    }
                    var firstStoreCode = (tenantStoreInfoAfter?.Storecodes ?? new List<string>()).FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(firstStoreCode))
                    {
                        var normalizedCode = firstStoreCode.Trim();

                        // Load the persisted tenant-level configuration (StoreCode was saved as empty string at registration)
                        var persistedCfg = await _unitOfWork.DbContext.StoreConfigurations
                            .FirstOrDefaultAsync(x => x.TenantId == tenantid && (x.StoreCode == null || x.StoreCode == string.Empty));

                        if (persistedCfg != null && string.IsNullOrWhiteSpace(persistedCfg.StoreCode))
                        {
                            persistedCfg.StoreCode = normalizedCode;

                            // Update ConfigurationJson StoreCode property if present
                            try
                            {
                                var j = JObject.Parse(persistedCfg.ConfigurationJson ?? string.Empty);
                                j["StoreCode"] = normalizedCode;
                                // If currency properties are present in the JSON, copy them to the dedicated columns
                                try
                                {
                                    var cc = j["CurrencyCode"]?.ToString();
                                    if (!string.IsNullOrWhiteSpace(cc)) persistedCfg.CurrencyCode = cc;
                                    var cs = j["CurrencySymbol"]?.ToString();
                                    if (!string.IsNullOrWhiteSpace(cs)) persistedCfg.CurrencySymbol = cs;
                                    var cl = j["CurrencyLocale"]?.ToString();
                                    if (!string.IsNullOrWhiteSpace(cl)) persistedCfg.CurrencyLocale = cl;
                                    if (j["CurrencyDecimalDigits"] != null && int.TryParse(j["CurrencyDecimalDigits"].ToString(), out var digs)) persistedCfg.CurrencyDecimalDigits = digs;
                                }
                                catch { /* swallow secondary parse errors to avoid failing the whole update */ }

                                persistedCfg.ConfigurationJson = j.ToString(Newtonsoft.Json.Formatting.None);
                            }
                            catch
                            {
                                // If parsing fails, regenerate minimal JSON with the new StoreCode while preserving TenantName when possible
                                string tenantName = tenantDto?.Email ?? string.Empty;
                                var cfgObj = new { TenantName = tenantName, StoreCode = normalizedCode };
                                persistedCfg.ConfigurationJson = Newtonsoft.Json.JsonConvert.SerializeObject(cfgObj);
                            }

                            await _unitOfWork.SaveChangesAsync();
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Failed to update tenant-level StoreConfiguration StoreCode for TenantId {TenantId}", tenantid);
                }

                // Note: semaphore is released in the outer finally block to ensure a
                // single release happens exactly once for the local 'sem' instance.

                // Return 200 OK for success. The response body contains the TenantId
                // and a human-friendly message. The per-email semaphore was held for
                // the duration of persistence and tenant store creation to prevent
                // concurrent duplicates.
                return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", TenantId = tenantid, Message = registrationMessage, TenantName = tenantDto.TenantName });
                }
                finally
                {
                    // release the semaphore so other attempts for this email can proceed
                    try { sem.Release(); } catch { }
                }
            }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Unhandled exception in Register for Email={Email}", tenantDto?.Email);
                return ActionSet.ActionReturnType(HttpStatusCode.InternalServerError, new IOResponse { StatusCode = "500", TenantId = "", Message = IdentityValidationMessage.IDENTITY_INSERT_ERROR_MESSAGE });
            }
            // Fallback return to satisfy all control-flow paths. In practice the catch above returns for exceptions.
            return ActionSet.ActionReturnType(HttpStatusCode.InternalServerError, new IOResponse { StatusCode = "500", TenantId = "", Message = IdentityValidationMessage.IDENTITY_INSERT_ERROR_MESSAGE });
        }
        private const string StorePendingActivationMessage = "Store is pending activation by super admin.";

        private const string TenantPendingApprovalMessage = "Your account is pending approval by super admin.";

        private const string TenantRejectedMessage = "Your account registration was rejected. Please contact the administrator.";

        /// <summary>
        /// Returns the subset of <paramref name="storeCodes"/> that are activated for the tenant.
        /// Store codes without a status row are treated as active so stores created before the
        /// activation workflow was introduced keep working.
        /// </summary>
        private async Task<List<string>> FilterActiveStoreCodesAsync(string tenantId, List<string> storeCodes)
        {
            if (storeCodes == null || storeCodes.Count == 0)
            {
                return new List<string>();
            }

            var statuses = await _unitOfWork.DbContext.TenantStoreStatuses
                .Where(x => x.TenantId == tenantId)
                .ToListAsync();

            return storeCodes
                .Where(code =>
                {
                    var status = statuses.FirstOrDefault(s => string.Equals(s.StoreCode, code, StringComparison.OrdinalIgnoreCase));
                    return status == null || status.IsActive;
                })
                .ToList();
        }

        public async Task<ActionReturnType> TenantLogin(string eMail, string password, string storeCode = null)
        {
            if (!string.IsNullOrEmpty(eMail))
            {
                // Log runtime DB target and incoming request values to help diagnose "not found" issues.
                try
                {
                    var conn = _unitOfWork.DbContext.Database.GetDbConnection();
                    _logger?.LogInformation("TenantLogin request - DB: {DataSource}/{Database}, Email: {Email}, StoreCode: {StoreCode}", conn.DataSource, conn.Database, eMail, storeCode);
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Failed to read DB connection info inside TenantLogin");
                }
                // Super admins are global accounts that are not linked to a tenant or a store.
                // They are resolved first so tenant lookups never shadow them.
                var superAdminEmail = eMail.Trim();
                var normalizedSuperAdminEmail = superAdminEmail.ToLower();
                var superAdmin = await _unitOfWork.DbContext.SuperAdmins
                    .FirstOrDefaultAsync(sa => sa.IsActive
                        && sa.Email != null
                        && sa.Email.ToLower() == normalizedSuperAdminEmail);

                if (superAdmin != null
                    && PasswordHasher.Verify(superAdmin.Password, password, out var superAdminNeedsUpgrade))
                {
                    if (superAdminNeedsUpgrade)
                    {
                        superAdmin.Password = PasswordHasher.Hash(password);
                    }

                    superAdmin.LastLoginDate = DateTime.UtcNow;
                    await _unitOfWork.SaveChangesAsync();
                    // Preserve existing selection of message based on whether the super admin has changed their password.
                    var superAdminMessage = superAdmin.IsPasswordChanged
                        ? IdentityValidationMessage.IDENTITY_DATAFOUND_LOGIN_MESSAGE
                        : IdentityValidationMessage.IDENTITY_DATAFOUND_PASSWORDCHANGE_MESSAGE;
                    var (superAdminToken, superAdminTokenExpiresAtUtc) = GenerateAccessToken(superAdmin.Email, "SuperAdmin", null, new List<string>());

                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
                    {
                        StatusCode = "200",
                        Email = superAdmin.Email,
                        Storecodes = new List<string>(),
                        Message = superAdminMessage,
                        UserRole = "SuperAdmin",
                        MustChangePassword = superAdmin.IsPasswordChanged ? (bool?)false : true,
                        AccessToken = superAdminToken,
                        AccessTokenExpiresAtUtc = superAdminTokenExpiresAtUtc
                    });
                }

                // If a storeCode was supplied, prefer authenticating as a store user first
                // so callers explicitly targeting a store don't get shadowed by a tenant row
                // that happens to use the same email address.
                var normalizedEmailForStore = eMail.Trim();
                var normalizedStoreCodeForStore = string.IsNullOrWhiteSpace(storeCode) ? string.Empty : storeCode.Trim();

                if (!string.IsNullOrWhiteSpace(normalizedStoreCodeForStore))
                {
                    var storeUsersQueryForStore = _unitOfWork.DbContext.StoreUsers
                        .Where(su => su.Email == normalizedEmailForStore && su.IsActive && su.StoreCode == normalizedStoreCodeForStore);

                    var candidateStoreUsersForStore = await storeUsersQueryForStore.ToListAsync();

                    var matchedStoreUsersForStore = new List<StoreUserEntity>();
                    var storeUsersNeedingUpgradeForStore = new List<StoreUserEntity>();
                    foreach (var candidate in candidateStoreUsersForStore)
                    {
                        if (PasswordHasher.Verify(candidate.Password, password, out var storeUserNeedsUpgrade))
                        {
                            matchedStoreUsersForStore.Add(candidate);
                            if (storeUserNeedsUpgrade)
                            {
                                storeUsersNeedingUpgradeForStore.Add(candidate);
                            }
                        }
                    }

                    if (matchedStoreUsersForStore.Any())
                    {
                        if (storeUsersNeedingUpgradeForStore.Any())
                        {
                            var upgradedHash = PasswordHasher.Hash(password);
                            foreach (var storeUser in storeUsersNeedingUpgradeForStore)
                            {
                                storeUser.Password = upgradedHash;
                            }

                            await _unitOfWork.SaveChangesAsync();
                        }

                        var primaryStoreUser = matchedStoreUsersForStore.First();
                        var tenantForStoreUser = await _unitOfWork.DbContext.Tenants.FirstOrDefaultAsync(t => t.TenantId == primaryStoreUser.TenantId);

                        // Store users inherit their tenant's approval state.
                        if (tenantForStoreUser != null && !TenantApprovalStatus.IsApproved(tenantForStoreUser.ApprovalStatus))
                        {
                            var storeUserTenantRejected = string.Equals(tenantForStoreUser.ApprovalStatus, TenantApprovalStatus.Rejected, StringComparison.OrdinalIgnoreCase);

                            return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse
                            {
                                StatusCode = "403",
                                Email = eMail,
                                Storecodes = new List<string>(),
                                Message = storeUserTenantRejected ? TenantRejectedMessage : TenantPendingApprovalMessage
                            });
                        }

                        var matchedStores = matchedStoreUsersForStore
                            .Select(x => x.StoreCode)
                            .Where(x => !string.IsNullOrWhiteSpace(x))
                            .Select(x => x.Trim())
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        matchedStores = await FilterActiveStoreCodesAsync(primaryStoreUser.TenantId, matchedStores);

                        if (matchedStores.Count == 0)
                        {
                            return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse
                            {
                                StatusCode = "403",
                                Email = eMail,
                                Message = StorePendingActivationMessage
                            });
                        }

                        var (storeUserToken, storeUserTokenExpiresAtUtc) = GenerateAccessToken(
                            tenantForStoreUser?.Email ?? eMail,
                            string.IsNullOrWhiteSpace(primaryStoreUser.Role) ? "StoreUser" : primaryStoreUser.Role,
                            primaryStoreUser.TenantId,
                            matchedStores,
                            tenantForStoreUser?.Email ?? eMail,
                            tenantForStoreUser?.SubscriptionStatus,
                            tenantForStoreUser?.TrialEndUtc);

                        return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
                        {
                            StatusCode = "200",
                            Email = tenantForStoreUser?.Email ?? eMail,
                            Storecodes = matchedStores,
                            Message = IdentityValidationMessage.IDENTITY_DATAFOUND_LOGIN_MESSAGE,
                            UserRole = string.IsNullOrWhiteSpace(primaryStoreUser.Role) ? "StoreUser" : primaryStoreUser.Role,
                            AccessToken = storeUserToken,
                            AccessTokenExpiresAtUtc = storeUserTokenExpiresAtUtc
                        });
                    }
                    // fall through to tenant flow if no matching store user found
                }

                var tenantregistryresult = await GetTenantByEmailAsync(eMail);
                if (tenantregistryresult != null)
                {
                    string tenantId = tenantregistryresult.TenantId;
                    var tenantstoreinforesult = await GetTenantStoreByTenantIdAsync(tenantId);

                    if (tenantstoreinforesult != null
                        && PasswordHasher.Verify(tenantstoreinforesult.Password, password, out var tenantNeedsUpgrade))
                    {
                        // Credentials are valid, but the tenant itself must be approved by a super
                        // admin before any store can be accessed.
                        if (!TenantApprovalStatus.IsApproved(tenantregistryresult.ApprovalStatus))
                        {
                            var isRejected = string.Equals(tenantregistryresult.ApprovalStatus, TenantApprovalStatus.Rejected, StringComparison.OrdinalIgnoreCase);
                            var approvalMessage = isRejected ? TenantRejectedMessage : TenantPendingApprovalMessage;

                            if (isRejected && !string.IsNullOrWhiteSpace(tenantregistryresult.ApprovalReason))
                            {
                                approvalMessage = $"{approvalMessage} Reason: {tenantregistryresult.ApprovalReason}";
                            }

                            return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse
                            {
                                StatusCode = "403",
                                Email = eMail,
                                Storecodes = new List<string>(),
                                Message = approvalMessage
                            });
                        }

                        if (tenantNeedsUpgrade)
                        {
                            tenantstoreinforesult.Password = PasswordHasher.Hash(password);
                            await _unitOfWork.SaveChangesAsync();
                        }

                        var assignedStoreCodes = (tenantstoreinforesult.Storecodes ?? new List<string>())
                            .Where(x => !string.IsNullOrWhiteSpace(x))
                            .Select(x => x.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();


                        var tenantStoreCodes = await FilterActiveStoreCodesAsync(tenantId, assignedStoreCodes);

                        if (tenantstoreinforesult.IsPasswordChanged == false)
                        {
                            var (tenantPasswordChangeToken, tenantPasswordChangeTokenExpiresAtUtc) = GenerateAccessToken(
                                eMail,
                                "Admin",
                                tenantId,
                                tenantStoreCodes,
                                tenantregistryresult.Email ?? eMail,
                                tenantregistryresult.SubscriptionStatus,
                                tenantregistryresult.TrialEndUtc);
                            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = eMail, Storecodes = tenantStoreCodes, Message = IdentityValidationMessage.IDENTITY_DATAFOUND_PASSWORDCHANGE_MESSAGE, UserRole = "Admin", AccessToken = tenantPasswordChangeToken, AccessTokenExpiresAtUtc = tenantPasswordChangeTokenExpiresAtUtc });
                        }

                        // The tenant password is shared by every store, so a store that is assigned
                        // but still awaiting activation must report the activation reason instead of
                        // falling through and looking like a credential problem.
                        var requestedStoreCode = string.IsNullOrWhiteSpace(storeCode) ? string.Empty : storeCode.Trim();
                        if (!string.IsNullOrWhiteSpace(requestedStoreCode)
                            && assignedStoreCodes.Contains(requestedStoreCode, StringComparer.OrdinalIgnoreCase)
                            && !tenantStoreCodes.Contains(requestedStoreCode, StringComparer.OrdinalIgnoreCase))
                        {
                            return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse { StatusCode = "403", Email = eMail, Storecodes = tenantStoreCodes, Message = StorePendingActivationMessage });
                        }

                        if (tenantStoreCodes.Count == 0)
                        {
                            return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse { StatusCode = "403", Email = eMail, Storecodes = tenantStoreCodes, Message = StorePendingActivationMessage });
                        }

                        var (tenantLoginToken, tenantLoginTokenExpiresAtUtc) = GenerateAccessToken(
                            eMail,
                            "Admin",
                            tenantId,
                            tenantStoreCodes,
                            tenantregistryresult.Email ?? eMail,
                            tenantregistryresult.SubscriptionStatus,
                            tenantregistryresult.TrialEndUtc);
                        return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = eMail, Storecodes = tenantStoreCodes, Message = IdentityValidationMessage.IDENTITY_DATAFOUND_LOGIN_MESSAGE, UserRole = "Admin", AccessToken = tenantLoginToken, AccessTokenExpiresAtUtc = tenantLoginTokenExpiresAtUtc });
                    }
                }

                // Only run the general store-user lookup when the caller did NOT supply a storeCode.
                // When a storeCode was supplied we already attempted store-user auth above and returned
                // if it succeeded. This avoids duplicating the same work.
                if (string.IsNullOrWhiteSpace(storeCode))
                {
                    var normalizedEmail = eMail.Trim();
                    var normalizedStoreCode = string.IsNullOrWhiteSpace(storeCode) ? string.Empty : storeCode.Trim();

                    var storeUsersQuery = _unitOfWork.DbContext.StoreUsers
                        .Where(su => su.Email == normalizedEmail && su.IsActive);

                    if (!string.IsNullOrWhiteSpace(normalizedStoreCode))
                    {
                        storeUsersQuery = storeUsersQuery.Where(su => su.StoreCode == normalizedStoreCode);
                    }

                    var candidateStoreUsers = await storeUsersQuery.ToListAsync();

                    var matchedStoreUsers = new List<StoreUserEntity>();
                    var storeUsersNeedingUpgrade = new List<StoreUserEntity>();
                    _logger?.LogInformation("Found {Count} candidate store users for email {Email}", candidateStoreUsers.Count, normalizedEmail);
                    foreach (var candidate in candidateStoreUsers)
                    {
                        try
                        {
                            var verified = PasswordHasher.Verify(candidate.Password, password, out var storeUserNeedsUpgrade);
                            _logger?.LogInformation("Password verify for StoreUser {Email} (TenantId={TenantId}, StoreCode={StoreCode}) => {Verified}", candidate.Email, candidate.TenantId, candidate.StoreCode, verified);
                            if (verified)
                            {
                                matchedStoreUsers.Add(candidate);
                                if (storeUserNeedsUpgrade)
                                {
                                    storeUsersNeedingUpgrade.Add(candidate);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger?.LogWarning(ex, "Password verification failed for StoreUser {Email}", candidate?.Email);
                        }
                    }

                    if (matchedStoreUsers.Any())
                    {
                        if (storeUsersNeedingUpgrade.Any())
                        {
                            var upgradedHash = PasswordHasher.Hash(password);
                            foreach (var storeUser in storeUsersNeedingUpgrade)
                            {
                                storeUser.Password = upgradedHash;
                            }

                            await _unitOfWork.SaveChangesAsync();
                        }

                        var primaryStoreUser = matchedStoreUsers.First();
                        var tenantForStoreUser = await _unitOfWork.DbContext.Tenants.FirstOrDefaultAsync(t => t.TenantId == primaryStoreUser.TenantId);

                        // Store users inherit their tenant's approval state.
                        if (tenantForStoreUser != null && !TenantApprovalStatus.IsApproved(tenantForStoreUser.ApprovalStatus))
                        {
                            var storeUserTenantRejected = string.Equals(tenantForStoreUser.ApprovalStatus, TenantApprovalStatus.Rejected, StringComparison.OrdinalIgnoreCase);

                            return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse
                            {
                                StatusCode = "403",
                                Email = eMail,
                                Storecodes = new List<string>(),
                                Message = storeUserTenantRejected ? TenantRejectedMessage : TenantPendingApprovalMessage
                            });
                        }

                        var matchedStores = matchedStoreUsers
                            .Select(x => x.StoreCode)
                            .Where(x => !string.IsNullOrWhiteSpace(x))
                            .Select(x => x.Trim())
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList();

                        matchedStores = await FilterActiveStoreCodesAsync(primaryStoreUser.TenantId, matchedStores);

                        if (matchedStores.Count == 0)
                        {
                            return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse
                            {
                                StatusCode = "403",
                                Email = eMail,
                                Message = StorePendingActivationMessage
                            });
                        }

                        var (fallbackStoreUserToken, fallbackStoreUserTokenExpiresAtUtc) = GenerateAccessToken(
                            tenantForStoreUser?.Email ?? eMail,
                            string.IsNullOrWhiteSpace(primaryStoreUser.Role) ? "StoreUser" : primaryStoreUser.Role,
                            primaryStoreUser.TenantId,
                            matchedStores,
                            tenantForStoreUser?.Email ?? eMail,
                            tenantForStoreUser?.SubscriptionStatus,
                            tenantForStoreUser?.TrialEndUtc);

                        return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
                        {
                            StatusCode = "200",
                            Email = tenantForStoreUser?.Email ?? eMail,
                            Storecodes = matchedStores,
                            Message = IdentityValidationMessage.IDENTITY_DATAFOUND_LOGIN_MESSAGE,
                            UserRole = string.IsNullOrWhiteSpace(primaryStoreUser.Role) ? "StoreUser" : primaryStoreUser.Role,
                            AccessToken = fallbackStoreUserToken,
                            AccessTokenExpiresAtUtc = fallbackStoreUserTokenExpiresAtUtc
                        });
                    }
                }

                var normalizedLoginEmail = (eMail ?? string.Empty).Trim().ToLower();
                var hasKnownAccount = await _unitOfWork.DbContext.Tenants.AnyAsync(x => x.Email != null && x.Email.ToLower() == normalizedLoginEmail)
                    || await _unitOfWork.DbContext.StoreUsers.AnyAsync(x => x.Email != null && x.Email.ToLower() == normalizedLoginEmail)
                    || await _unitOfWork.DbContext.SuperAdmins.AnyAsync(x => x.Email != null && x.Email.ToLower() == normalizedLoginEmail);

                if (!hasKnownAccount)
                {
                    return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                    {
                        StatusCode = "404",
                        Email = eMail,
                        Message = "User account not found. Please check your email address or contact your administrator."
                    });
                }

                return ActionSet.ActionReturnType(HttpStatusCode.Unauthorized, new IOResponse
                {
                    StatusCode = "401",
                    Email = eMail,
                    Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_LOGIN_MESSAGE
                });
            }
            else
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse { StatusCode = "200", Email = eMail, Message = IdentityValidationMessage.IDENTITY_TENANT_NOT_FOUND });
            }
        }

        public async Task<ActionReturnType> CreateTenantStore(string tenantEmail, string storeCode)
        {
            try
            {
                // Some callers execute inside ambient TransactionScope.
                // Suppress it here so this API flow controls its own transaction boundaries.
                using (var suppressedScope = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled))
                {
                    var result = await CreateTenantStoreCore(tenantEmail, storeCode);
                    suppressedScope.Complete();
                    return result;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create a tenant store.");
                throw;
            }
        }

        private async Task<ActionReturnType> CreateTenantStoreCore(string tenantEmail, string storeCode)
        {
            var normalizedEmail = (tenantEmail ?? string.Empty).Trim();
            var normalizedStoreCode = (storeCode ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(normalizedEmail) || string.IsNullOrWhiteSpace(normalizedStoreCode))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Tenant email and store code are required."
                });
            }

            var tenant = await GetTenantByEmailAsync(normalizedEmail);
            if (tenant == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Tenant not found."
                });
            }

            var tenantStoreInfo = await GetTenantStoreByTenantIdAsync(tenant.TenantId);
            if (tenantStoreInfo == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Tenant store profile not found."
                });
            }

            var existingStoreCodes = (tenantStoreInfo.Storecodes ?? new List<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (existingStoreCodes.Contains(normalizedStoreCode, StringComparer.OrdinalIgnoreCase))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.Conflict, new IOResponse
                {
                    StatusCode = "409",
                    Message = "Store code already exists.",
                    Storecodes = existingStoreCodes
                });
            }
            existingStoreCodes.Add(normalizedStoreCode);
            tenantStoreInfo.Storecodes = existingStoreCodes;

            var existingStatus = await _unitOfWork.DbContext.TenantStoreStatuses
                .FirstOrDefaultAsync(x => x.TenantId == tenant.TenantId && x.StoreCode == normalizedStoreCode);

            if (existingStatus == null)
            {
                _unitOfWork.DbContext.TenantStoreStatuses.Add(new TenantStoreStatusEntity
                {
                    TenantId = tenant.TenantId,
                    StoreCode = normalizedStoreCode,
                    IsActive = false,
                    CreatedDate = DateTime.UtcNow
                });
            }

            try
            {
                // Resolve currency: priority -> tenantStoreInfo columns -> tenant-level config -> country defaults
                string currencyCode = null;
                string currencySymbol = null;
                string currencyLocale = null;
                int? currencyDigits = null;

                if (!string.IsNullOrWhiteSpace(tenantStoreInfo?.CurrencyCode)) currencyCode = tenantStoreInfo.CurrencyCode;
                if (!string.IsNullOrWhiteSpace(tenantStoreInfo?.CurrencySymbol)) currencySymbol = tenantStoreInfo.CurrencySymbol;
                if (!string.IsNullOrWhiteSpace(tenantStoreInfo?.CurrencyLocale)) currencyLocale = tenantStoreInfo.CurrencyLocale;
                if (tenantStoreInfo?.CurrencyDecimalDigits.HasValue == true) currencyDigits = tenantStoreInfo.CurrencyDecimalDigits;

                var tenantLevelCfg = await _unitOfWork.DbContext.StoreConfigurations
                    .FirstOrDefaultAsync(x => x.TenantId == tenant.TenantId && (x.StoreCode == null || x.StoreCode == string.Empty));

                if (tenantLevelCfg != null)
                {
                    currencyCode = currencyCode ?? tenantLevelCfg.CurrencyCode;
                    currencySymbol = currencySymbol ?? tenantLevelCfg.CurrencySymbol;
                    currencyLocale = currencyLocale ?? tenantLevelCfg.CurrencyLocale;
                    currencyDigits = currencyDigits ?? tenantLevelCfg.CurrencyDecimalDigits;
                }

                    if (string.IsNullOrWhiteSpace(currencyCode) || string.IsNullOrWhiteSpace(currencySymbol) || string.IsNullOrWhiteSpace(currencyLocale) || currencyDigits == null)
                    {
                        var defaultCfg = CountryCurrencyMapping.Resolve(tenant.CountryCode, tenant.Country);
                        if (defaultCfg != null)
                        {
                            currencyCode = currencyCode ?? defaultCfg.CurrencyCode;
                            currencySymbol = currencySymbol ?? defaultCfg.CurrencySymbol;
                            currencyLocale = currencyLocale ?? defaultCfg.CurrencyLocale;
                            currencyDigits = currencyDigits ?? defaultCfg.DecimalDigits;
                        }
                    }

                    // Persist resolved currency to tenant store info so it is available for future store creations
                    if (tenantStoreInfo != null)
                    {
                        tenantStoreInfo.CurrencyCode = currencyCode;
                        tenantStoreInfo.CurrencySymbol = currencySymbol;
                        tenantStoreInfo.CurrencyLocale = currencyLocale;
                        tenantStoreInfo.CurrencyDecimalDigits = currencyDigits;
                    }

                // Ensure store configuration exists for the new store and contains comprehensive JSON
                var existingCfg = await _unitOfWork.DbContext.StoreConfigurations
                    .FirstOrDefaultAsync(x => x.TenantId == tenant.TenantId && x.StoreCode == normalizedStoreCode);

                if (existingCfg == null)
                {
                    string configurationJson = tenantLevelCfg?.ConfigurationJson ?? Newtonsoft.Json.JsonConvert.SerializeObject(new { TenantName = tenant.Email, StoreCode = normalizedStoreCode });

                    try
                    {
                        var j = JObject.Parse(configurationJson ?? string.Empty);
                        j["TenantName"] = tenant.Email;
                        j["StoreCode"] = normalizedStoreCode;
                        if (!string.IsNullOrWhiteSpace(currencyCode)) j["CurrencyCode"] = currencyCode;
                        if (!string.IsNullOrWhiteSpace(currencySymbol)) j["CurrencySymbol"] = currencySymbol;
                        if (!string.IsNullOrWhiteSpace(currencyLocale)) j["CurrencyLocale"] = currencyLocale;
                        if (currencyDigits.HasValue) j["CurrencyDecimalDigits"] = currencyDigits.Value;
                        configurationJson = j.ToString(Newtonsoft.Json.Formatting.None);
                    }
                    catch
                    {
                        configurationJson = Newtonsoft.Json.JsonConvert.SerializeObject(new
                        {
                            TenantName = tenant.Email,
                            StoreCode = normalizedStoreCode,
                            CurrencyCode = currencyCode,
                            CurrencySymbol = currencySymbol,
                            CurrencyLocale = currencyLocale,
                            CurrencyDecimalDigits = currencyDigits
                        });
                    }

                    var cfgEntity = new StoreConfigurationEntity
                    {
                        TenantId = tenant.TenantId,
                        StoreCode = normalizedStoreCode,
                        ConfigurationJson = configurationJson,
                        CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? null : currencyCode,
                        CurrencySymbol = string.IsNullOrWhiteSpace(currencySymbol) ? null : currencySymbol,
                        CurrencyLocale = string.IsNullOrWhiteSpace(currencyLocale) ? null : currencyLocale,
                        CurrencyDecimalDigits = currencyDigits,
                        CreatedDate = DateTime.UtcNow,
                        CreatedBy = tenant.Email,
                        ModifiedDate = DateTime.UtcNow,
                        ModifiedBy = tenant.Email
                    };

                    _unitOfWork.DbContext.StoreConfigurations.Add(cfgEntity);
                }

                await _unitOfWork.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed while creating store {StoreCode} for TenantId {TenantId}", normalizedStoreCode, tenant.TenantId);
                throw;
            }

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = "Store created successfully. It is inactive until a super admin activates it.",
                Storecodes = existingStoreCodes
            });
        }

        public async Task<ActionReturnType> GetTenantStoreStatuses(string tenantEmail)
        {
            var tenant = await GetTenantByEmailAsync((tenantEmail ?? string.Empty).Trim());
            if (tenant == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Tenant not found.",
                    StoreStatuses = new List<TenantStoreStatusDto>()
                });
            }

            var tenantStoreInfo = await GetTenantStoreByTenantIdAsync(tenant.TenantId);
            var storeCodes = (tenantStoreInfo?.Storecodes ?? new List<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var statuses = await _unitOfWork.DbContext.TenantStoreStatuses
                .Where(x => x.TenantId == tenant.TenantId)
                .ToListAsync();

            var result = storeCodes
                .Select(code =>
                {
                    var status = statuses.FirstOrDefault(s => string.Equals(s.StoreCode, code, StringComparison.OrdinalIgnoreCase));
                    return new TenantStoreStatusDto
                    {
                        StoreCode = code,
                        // Treat missing status as inactive: newly created stores are inactive until a super admin activates them.
                        IsActive = status?.IsActive ?? false,
                        ActivatedBy = status?.ActivatedBy,
                        ActivatedDate = status?.ActivatedDate
                    };
                })
                .ToList();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = "Store statuses fetched successfully.",
                Storecodes = storeCodes,
                StoreStatuses = result
            });
        }

        /// <summary>
        /// Returns the activation state of every store across all tenants. Used by the
        /// super admin approval screen, which is not scoped to a single tenant.
        /// </summary>
        public async Task<ActionReturnType> GetAllStoreStatuses()
        {
            var tenants = await _unitOfWork.DbContext.Tenants.ToListAsync();
            var tenantStoreInfos = await _unitOfWork.DbContext.TenantStoreInfos.ToListAsync();
            var statuses = await _unitOfWork.DbContext.TenantStoreStatuses.ToListAsync();
            var storeConfigurations = await _unitOfWork.DbContext.StoreConfigurations.ToListAsync();

            var result = new List<TenantStoreStatusDto>();

            foreach (var tenant in tenants)
            {
                var storeInfo = tenantStoreInfos.FirstOrDefault(x => x.TenantId == tenant.TenantId);
                var storeCodes = (storeInfo?.Storecodes ?? new List<string>())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (var code in storeCodes)
                {
                    var status = statuses.FirstOrDefault(s => s.TenantId == tenant.TenantId
                        && string.Equals(s.StoreCode, code, StringComparison.OrdinalIgnoreCase));

                    var storeConfiguration = storeConfigurations.FirstOrDefault(c => c.TenantId == tenant.TenantId
                        && string.Equals((c.StoreCode ?? string.Empty).Trim(), code, StringComparison.OrdinalIgnoreCase));
                    var tenantLevelConfiguration = storeConfigurations.FirstOrDefault(c => c.TenantId == tenant.TenantId
                        && string.IsNullOrWhiteSpace(c.StoreCode));

                    var currencyCode = (storeConfiguration?.CurrencyCode ?? tenantLevelConfiguration?.CurrencyCode ?? storeInfo?.CurrencyCode)?.Trim();
                    var currencySymbol = (storeConfiguration?.CurrencySymbol ?? tenantLevelConfiguration?.CurrencySymbol ?? storeInfo?.CurrencySymbol)?.Trim();

                    var tenantIsApproved = TenantApprovalStatus.IsApproved(tenant.ApprovalStatus);
                    var storeInfoStatus = (storeInfo?.Status ?? string.Empty).Trim();
                    var storeInfoIsActive = string.Equals(storeInfoStatus, "Active", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(storeInfoStatus, "Approved", StringComparison.OrdinalIgnoreCase);

                    var effectiveIsActive = tenantIsApproved && (status?.IsActive ?? storeInfoIsActive);

                    result.Add(new TenantStoreStatusDto
                    {
                        StoreCode = code,
                        IsActive = effectiveIsActive,
                        CurrencyCode = currencyCode,
                        CurrencySymbol = currencySymbol,
                        ActivatedBy = status?.ActivatedBy,
                        ActivatedDate = status?.ActivatedDate,
                        TenantId = tenant.TenantId,
                        TenantName = tenant.TenantName,
                        TenantEmail = tenant.Email
                    });
                }
            }

            result = result
                .OrderBy(x => x.IsActive)
                .ThenBy(x => x.TenantName)
                .ThenBy(x => x.StoreCode)
                .ToList();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = "Store statuses fetched successfully.",
                StoreStatuses = result
            });
        }

        public async Task<ActionReturnType> SetTenantStoreActiveStatus(string tenantEmail, string storeCode, bool isActive, string activatedBy)
        {
            var normalizedStoreCode = (storeCode ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(tenantEmail) || string.IsNullOrWhiteSpace(normalizedStoreCode))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Tenant email and store code are required."
                });
            }

            var tenant = await GetTenantByEmailAsync(tenantEmail.Trim());
            if (tenant == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Tenant not found."
                });
            }

            var tenantStoreInfo = await GetTenantStoreByTenantIdAsync(tenant.TenantId);
            var belongsToTenant = (tenantStoreInfo?.Storecodes ?? new List<string>())
                .Any(x => string.Equals((x ?? string.Empty).Trim(), normalizedStoreCode, StringComparison.OrdinalIgnoreCase));

            if (!belongsToTenant)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Store code does not belong to tenant."
                });
            }

            var status = await _unitOfWork.DbContext.TenantStoreStatuses
                .FirstOrDefaultAsync(x => x.TenantId == tenant.TenantId && x.StoreCode == normalizedStoreCode);

            if (status == null)
            {
                status = new TenantStoreStatusEntity
                {
                    TenantId = tenant.TenantId,
                    StoreCode = normalizedStoreCode,
                    CreatedDate = DateTime.UtcNow
                };

                _unitOfWork.DbContext.TenantStoreStatuses.Add(status);
            }

            status.IsActive = isActive;
            status.ActivatedBy = activatedBy;
            status.ActivatedDate = DateTime.UtcNow;

            await _unitOfWork.SaveChangesAsync();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = isActive
                    ? $"Store {normalizedStoreCode} activated successfully."
                    : $"Store {normalizedStoreCode} deactivated successfully."
            });
        }

        /// <summary>
        /// Activates or deactivates a store without knowing its tenant up front. The owning
        /// tenant is resolved from the store code so super admins can approve any store.
        /// </summary>
        public async Task<ActionReturnType> SetStoreActiveStatusByStoreCode(string storeCode, bool isActive, string activatedBy)
        {
            var normalizedStoreCode = (storeCode ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(normalizedStoreCode))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Store code is required."
                });
            }

            var owningTenantIds = (await _unitOfWork.DbContext.TenantStoreInfos.ToListAsync())
                .Where(info => (info.Storecodes ?? new List<string>())
                    .Any(x => string.Equals((x ?? string.Empty).Trim(), normalizedStoreCode, StringComparison.OrdinalIgnoreCase)))
                .Select(info => info.TenantId)
                .Distinct()
                .ToList();

            if (owningTenantIds.Count == 0)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = $"Store {normalizedStoreCode} was not found."
                });
            }

            if (owningTenantIds.Count > 1)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.Conflict, new IOResponse
                {
                    StatusCode = "409",
                    Message = $"Store {normalizedStoreCode} is mapped to multiple tenants."
                });
            }

            var tenantId = owningTenantIds[0];
            var status = await _unitOfWork.DbContext.TenantStoreStatuses
                .FirstOrDefaultAsync(x => x.TenantId == tenantId && x.StoreCode == normalizedStoreCode);

            if (status == null)
            {
                status = new TenantStoreStatusEntity
                {
                    TenantId = tenantId,
                    StoreCode = normalizedStoreCode,
                    CreatedDate = DateTime.UtcNow
                };

                _unitOfWork.DbContext.TenantStoreStatuses.Add(status);
            }

            status.IsActive = isActive;
            status.ActivatedBy = activatedBy;
            status.ActivatedDate = DateTime.UtcNow;

            await _unitOfWork.SaveChangesAsync();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = isActive
                    ? $"Store {normalizedStoreCode} activated successfully."
                    : $"Store {normalizedStoreCode} deactivated successfully."
            });
        }

        /// <summary>
        /// Returns the approval state of every tenant for the super admin approval screen.
        /// </summary>
        public async Task<ActionReturnType> GetAllTenantApprovals()
        {
            var tenants = await _unitOfWork.DbContext.Tenants
                .AsNoTracking()
                .Select(tenant => new TenantApprovalDto
                {
                    TenantId = tenant.TenantId,
                    TenantName = tenant.TenantName,
                    Email = tenant.Email,
                    City = tenant.City,
                    Country = tenant.Country,
                    ApprovalStatus = tenant.ApprovalStatus,
                    ApprovalReason = tenant.ApprovalReason,
                    ApprovedBy = tenant.ApprovedBy,
                    ApprovalDate = tenant.ApprovalDate,
                    CreatedDate = tenant.CreatedDate,
                    PlanCode = tenant.PlanCode,
                    SubscriptionStatus = tenant.SubscriptionStatus,
                    TrialEndUtc = tenant.TrialEndUtc
                })
                .ToListAsync();
            var tenantStoreInfos = await _unitOfWork.DbContext.TenantStoreInfos.ToListAsync();

            var result = tenants.Select(tenant =>
            {
                var storeInfo = tenantStoreInfos.FirstOrDefault(x => x.TenantId == tenant.TenantId);
                var storeCount = (storeInfo?.Storecodes ?? new List<string>())
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();

                return new TenantApprovalDto
                {
                    TenantId = tenant.TenantId,
                    TenantName = tenant.TenantName,
                    Email = tenant.Email,
                    PhoneNumber = tenant.PhoneNumber,
                    City = tenant.City,
                    Country = tenant.Country,
                    ApprovalStatus = TenantApprovalStatus.Normalize(tenant.ApprovalStatus),
                    ApprovalReason = tenant.ApprovalReason,
                    ApprovedBy = tenant.ApprovedBy,
                    ApprovalDate = tenant.ApprovalDate,
                    CreatedDate = tenant.CreatedDate,
                    PlanCode = tenant.PlanCode,
                    SubscriptionStatus = tenant.SubscriptionStatus,
                    TrialEndUtc = tenant.TrialEndUtc,
                    StoreCount = storeCount
                };
            })
            // Pending tenants first so the super admin sees outstanding work at the top.
            .OrderBy(x => x.ApprovalStatus == TenantApprovalStatus.Pending ? 0 : 1)
            .ThenBy(x => x.TenantName)
            .ToList();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = "Tenant approvals fetched successfully.",
                TenantApprovals = result
            });
        }

        /// <summary>
        /// Approves or rejects a tenant. A reason is required when rejecting so the
        /// decision can be communicated back to the tenant.
        /// </summary>
        public async Task<ActionReturnType> SetTenantApprovalStatus(string tenantId, string approvalStatus, string reason, string actionedBy)
        {
            var normalizedTenantId = (tenantId ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(normalizedTenantId))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Tenant id is required."
                });
            }

            var requestedStatus = (approvalStatus ?? string.Empty).Trim();
            var isApprove = string.Equals(requestedStatus, TenantApprovalStatus.Approved, StringComparison.OrdinalIgnoreCase);
            var isReject = string.Equals(requestedStatus, TenantApprovalStatus.Rejected, StringComparison.OrdinalIgnoreCase);
            var isPending = string.Equals(requestedStatus, TenantApprovalStatus.Pending, StringComparison.OrdinalIgnoreCase);

            if (!isApprove && !isReject && !isPending)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Approval status must be Approved, Rejected or Pending."
                });
            }

            if (isReject && string.IsNullOrWhiteSpace(reason))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "A reason is required when rejecting a tenant."
                });
            }

            var tenant = await _unitOfWork.DbContext.Tenants.FirstOrDefaultAsync(x => x.TenantId == normalizedTenantId);
            if (tenant == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = $"Tenant {normalizedTenantId} was not found."
                });
            }

            var normalizedActionedBy = string.IsNullOrWhiteSpace(actionedBy) ? "Super Admin" : actionedBy.Trim();

            tenant.ApprovalStatus = isApprove
                ? TenantApprovalStatus.Approved
                : isReject ? TenantApprovalStatus.Rejected : TenantApprovalStatus.Pending;
            tenant.ApprovalReason = isReject ? reason.Trim() : null;
            tenant.ApprovedBy = normalizedActionedBy;
            tenant.ApprovalDate = DateTime.UtcNow;
            tenant.ModifiedDate = DateTime.UtcNow;

            // Also update the legacy TenantStoreInfos.Status to reflect approval state
            // so UI and authentication checks (which read TenantStoreInfos.Status) see the
            // correct active/inactive value. Do not modify other fields.
            var tenantStoreInfo = await GetTenantStoreByTenantIdAsync(tenant.TenantId);
            if (tenantStoreInfo != null)
            {
                tenantStoreInfo.Status = isApprove ? "Active" : (isReject ? "InActive" : tenantStoreInfo.Status);
            }

            await _unitOfWork.SaveChangesAsync();

            var approvalEmailWarning = string.Empty;
            if (isApprove)
            {
                try
                {
                    var approvalMailSent = await SendTenantApprovalConfirmationEmailAsync(tenant, normalizedActionedBy);
                    if (!approvalMailSent)
                    {
                        approvalEmailWarning = " Approval confirmation email could not be delivered.";
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Failed to send tenant approval confirmation email to {Email} for TenantId={TenantId}", tenant.Email, tenant.TenantId);
                    approvalEmailWarning = " Approval confirmation email could not be delivered.";
                }
            }

            var message = isApprove
                ? $"Tenant {tenant.TenantName} approved successfully.{approvalEmailWarning}"
                : isReject
                    ? $"Tenant {tenant.TenantName} rejected successfully."
                    : $"Tenant {tenant.TenantName} moved back to pending.";

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = message
            });
        }

        public async Task<ActionReturnType> GetSubscriptionPlans()
        {
            await EnsureDefaultSubscriptionPlansAsync();

            var plans = await _unitOfWork.DbContext.SubscriptionPlans
                .AsNoTracking()
                .OrderBy(x => x.PlanCode)
                .ThenBy(x => x.BillingCycle)
                .Select(x => new SubscriptionPlanDto
                {
                    PlanCode = x.PlanCode,
                    BillingCycle = x.BillingCycle,
                    Amount = x.Amount,
                    Currency = x.Currency,
                    IsActive = x.IsActive,
                    CreatedDateUtc = x.CreatedDateUtc,
                    ModifiedDateUtc = x.ModifiedDateUtc,
                    UpdatedBy = x.UpdatedBy
                })
                .ToListAsync();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new SubscriptionPlanCatalogResponseDto
            {
                Plans = plans
            });
        }

        private async Task EnsureDefaultSubscriptionPlansAsync()
        {
            await _subscriptionPlanSeedLock.WaitAsync();
            try
            {
            var defaults = new[]
            {
                new { PlanCode = "Standard", BillingCycle = "Monthly", Amount = 499.00m },
                new { PlanCode = "Standard", BillingCycle = "Yearly", Amount = 4999.00m },
                new { PlanCode = "Premium", BillingCycle = "Monthly", Amount = 899.00m },
                new { PlanCode = "Premium", BillingCycle = "Yearly", Amount = 8999.00m }
            };

            var existingKeys = await _unitOfWork.DbContext.SubscriptionPlans
                .Select(x => new { x.PlanCode, x.BillingCycle })
                .ToListAsync();

            var now = DateTime.UtcNow;
            var hasChanges = false;

            foreach (var plan in defaults)
            {
                var exists = existingKeys.Any(x =>
                    string.Equals((x.PlanCode ?? string.Empty).Trim(), plan.PlanCode, StringComparison.OrdinalIgnoreCase)
                    && string.Equals((x.BillingCycle ?? string.Empty).Trim(), plan.BillingCycle, StringComparison.OrdinalIgnoreCase));

                if (exists)
                {
                    continue;
                }

                _unitOfWork.DbContext.SubscriptionPlans.Add(new SubscriptionPlanEntity
                {
                    PlanCode = plan.PlanCode,
                    BillingCycle = plan.BillingCycle,
                    Amount = plan.Amount,
                    Currency = "INR",
                    IsActive = true,
                    CreatedDateUtc = now,
                    UpdatedBy = "System"
                });

                existingKeys.Add(new { PlanCode = plan.PlanCode, BillingCycle = plan.BillingCycle });
                hasChanges = true;
            }

            if (hasChanges)
            {
                await _unitOfWork.SaveChangesAsync();
            }
            }
            finally
            {
                _subscriptionPlanSeedLock.Release();
            }
        }

        public async Task<ActionReturnType> UpdateSubscriptionPlanPrice(SubscriptionPlanPriceUpdateRequestDto request, string actionedBy)
        {
            var normalizedPlanCode = (request?.PlanCode ?? string.Empty).Trim();
            var normalizedBillingCycle = NormalizeBillingCycle(request?.BillingCycle);

            if (string.IsNullOrWhiteSpace(normalizedPlanCode))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Plan code is required."
                });
            }

            if (string.IsNullOrWhiteSpace(normalizedBillingCycle))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Billing cycle must be Monthly or Yearly."
                });
            }

            if (request == null || request.Amount <= 0)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Amount must be greater than zero."
                });
            }

            var plan = await _unitOfWork.DbContext.SubscriptionPlans
                .FirstOrDefaultAsync(x => x.PlanCode == normalizedPlanCode && x.BillingCycle == normalizedBillingCycle);

            if (plan == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = $"Subscription plan {normalizedPlanCode} {normalizedBillingCycle} was not found."
                });
            }

            plan.Amount = decimal.Round(request.Amount, 2, MidpointRounding.AwayFromZero);
            plan.ModifiedDateUtc = DateTime.UtcNow;
            plan.UpdatedBy = string.IsNullOrWhiteSpace(actionedBy) ? "SuperAdmin" : actionedBy.Trim();

            await _unitOfWork.SaveChangesAsync();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = $"Subscription plan {normalizedPlanCode} {normalizedBillingCycle} price updated successfully."
            });
        }

        public async Task<ActionReturnType> SetSubscriptionPlanActiveStatus(SubscriptionPlanActiveStatusUpdateRequestDto request, string actionedBy)
        {
            var normalizedPlanCode = (request?.PlanCode ?? string.Empty).Trim();
            var normalizedBillingCycle = NormalizeBillingCycle(request?.BillingCycle);

            if (string.IsNullOrWhiteSpace(normalizedPlanCode))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Plan code is required."
                });
            }

            if (string.IsNullOrWhiteSpace(normalizedBillingCycle))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Billing cycle must be Monthly or Yearly."
                });
            }

            var plan = await _unitOfWork.DbContext.SubscriptionPlans
                .FirstOrDefaultAsync(x => x.PlanCode == normalizedPlanCode && x.BillingCycle == normalizedBillingCycle);

            if (plan == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = $"Subscription plan {normalizedPlanCode} {normalizedBillingCycle} was not found."
                });
            }

            plan.IsActive = request.IsActive;
            plan.ModifiedDateUtc = DateTime.UtcNow;
            plan.UpdatedBy = string.IsNullOrWhiteSpace(actionedBy) ? "SuperAdmin" : actionedBy.Trim();

            await _unitOfWork.SaveChangesAsync();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = request.IsActive
                    ? $"Subscription plan {normalizedPlanCode} {normalizedBillingCycle} activated successfully."
                    : $"Subscription plan {normalizedPlanCode} {normalizedBillingCycle} deactivated successfully."
            });
        }

        public async Task<ActionReturnType> CreateTenantSubscriptionPaymentOrder(CreateTenantSubscriptionPaymentOrderRequestDto request, ClaimsPrincipal user)
        {
            return await _razorpayIntegrationService.CreateTenantSubscriptionPaymentOrder(request, user);
        }

        public async Task<ActionReturnType> VerifyTenantSubscriptionCheckoutPayment(VerifyCheckoutPaymentRequestDto request, ClaimsPrincipal user)
        {
            return await _razorpayIntegrationService.VerifyTenantSubscriptionCheckoutPayment(request, user);
        }

        public async Task<ActionReturnType> ReconcileCapturedPayment(ReconcileCapturedPaymentRequestDto request)
        {
            return await _razorpayIntegrationService.ReconcileCapturedPayment(request);
        }

        public async Task<ActionReturnType> ProcessRazorpayWebhook(string rawPayload, string razorpaySignature)
        {
            return await _razorpayIntegrationService.ProcessRazorpayWebhook(rawPayload, razorpaySignature);
        }

        public async Task<ActionReturnType> GetTenantSubscriptionPaymentHistory(ClaimsPrincipal user)
        {
            return await _razorpayIntegrationService.GetTenantSubscriptionPaymentHistory(user);
        }

        public async Task<ActionReturnType> GetTenantSubscriptionOverview(ClaimsPrincipal user)
        {
            return await _razorpayIntegrationService.GetTenantSubscriptionOverview(user);
        }

        public async Task<ActionReturnType> UpdateTenantLocalizationSettings(string tenantEmail, TenantLocalizationSettingsDto model, ClaimsPrincipal user)
        {
            var normalizedEmail = (tenantEmail ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(normalizedEmail) || model == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Tenant email and localization settings are required."
                });
            }

            var callerEmail = user?.FindFirst(ClaimTypes.Name)?.Value
                              ?? user?.FindFirst(JwtRegisteredClaimNames.Email)?.Value;
            var callerRole = user?.FindFirst(ClaimTypes.Role)?.Value;

            var isSuperAdmin = string.Equals(callerRole, "SuperAdmin", StringComparison.OrdinalIgnoreCase);
            if (!isSuperAdmin && !string.Equals((callerEmail ?? string.Empty).Trim(), normalizedEmail, StringComparison.OrdinalIgnoreCase))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse
                {
                    StatusCode = "403",
                    Message = "You are not authorized to update localization settings for this tenant."
                });
            }

            var normalizedTimeZone = model.TimeZoneIana?.Trim();
            if (!IsValidTimeZoneIana(normalizedTimeZone))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Invalid timezone. Provide a valid IANA timezone identifier."
                });
            }

            var normalizedDialingCode = NormalizeDialingCode(model.PhoneDialingCode);
            if (string.IsNullOrWhiteSpace(normalizedDialingCode) || !DialingCodeRegex.IsMatch(normalizedDialingCode))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Invalid phone country calling code. Expected format like +91 or +971."
                });
            }

            var tenant = await _unitOfWork.DbContext.Tenants.FirstOrDefaultAsync(x => x.Email == normalizedEmail);
            if (tenant == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Tenant not found."
                });
            }

            if (!isSuperAdmin && !string.Equals((user?.FindFirst("tenantId")?.Value ?? string.Empty).Trim(), (tenant.TenantId ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse
                {
                    StatusCode = "403",
                    Message = "You are not authorized to update localization settings for this tenant."
                });
            }

            tenant.TimeZoneIana = normalizedTimeZone;
            tenant.PhoneDialingCode = normalizedDialingCode;
            tenant.ModifiedDate = DateTime.UtcNow;
            await _unitOfWork.SaveChangesAsync();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Email = tenant.Email,
                TenantId = tenant.TenantId,
                TimeZoneIana = tenant.TimeZoneIana,
                PhoneDialingCode = tenant.PhoneDialingCode,
                Message = "Tenant localization settings updated successfully."
            });
        }

        private static string NormalizeBillingCycle(string billingCycle)
        {
            var normalized = (billingCycle ?? string.Empty).Trim();
            if (string.Equals(normalized, "Monthly", StringComparison.OrdinalIgnoreCase))
            {
                return "Monthly";
            }

            if (string.Equals(normalized, "Yearly", StringComparison.OrdinalIgnoreCase))
            {
                return "Yearly";
            }

            return null;
        }

        private async Task<bool> SendTenantApprovalConfirmationEmailAsync(TenantEntity tenant, string actionedBy)
        {
            if (tenant == null || string.IsNullOrWhiteSpace(tenant.Email))
            {
                return false;
            }

            var resolvedTenantName = string.IsNullOrWhiteSpace(tenant.TenantName) ? "Tenant" : tenant.TenantName.Trim();
            var resolvedEmail = tenant.Email.Trim();
            var resolvedActionedBy = string.IsNullOrWhiteSpace(actionedBy) ? "Super Admin" : actionedBy.Trim();
            var loginUrl = ResolveTenantLoginUrl();

            var trialEndUtcText = tenant.TrialEndUtc.HasValue
                ? tenant.TrialEndUtc.Value.ToUniversalTime().ToString("dd MMM yyyy HH:mm") + " UTC"
                : "Not available";

            string trialRemainingText;
            if (!tenant.TrialEndUtc.HasValue)
            {
                trialRemainingText = "45-day free trial active";
            }
            else
            {
                var remainingDays = Math.Ceiling((tenant.TrialEndUtc.Value.ToUniversalTime() - DateTime.UtcNow).TotalDays);
                trialRemainingText = remainingDays > 0
                    ? $"{Convert.ToInt32(remainingDays)} day(s) remaining"
                    : "Trial expired";
            }

            var encodedTenantName = System.Net.WebUtility.HtmlEncode(resolvedTenantName);
            var encodedEmail = System.Net.WebUtility.HtmlEncode(resolvedEmail);
            var encodedApprover = System.Net.WebUtility.HtmlEncode(resolvedActionedBy);
            var encodedPlan = System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(tenant.PlanCode) ? "Standard" : tenant.PlanCode.Trim());
            var encodedSubscription = System.Net.WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(tenant.SubscriptionStatus) ? "TrialActive" : tenant.SubscriptionStatus.Trim());
            var encodedTrialEnd = System.Net.WebUtility.HtmlEncode(trialEndUtcText);
            var encodedTrialRemaining = System.Net.WebUtility.HtmlEncode(trialRemainingText);
            var hasLoginUrl = !string.IsNullOrWhiteSpace(loginUrl);
            var encodedLoginUrl = System.Net.WebUtility.HtmlEncode(loginUrl ?? string.Empty);

            StringBuilder sb = new StringBuilder();
            sb.Append("<div style='font-family:Segoe UI,Arial,sans-serif;color:#1f2937;font-size:14px;line-height:1.6;'>");
            sb.Append($"<p>Dear <strong>{encodedTenantName}</strong>,</p>");
            sb.Append("<p>Great news — your Excel Laundry Services tenant account has been <strong>approved</strong> by Super Admin.</p>");
            sb.Append("<p><strong>Your account summary</strong></p>");
            sb.Append("<table style='border-collapse:collapse;border:1px solid #d1d5db;min-width:520px;'>");
            sb.Append("<tr style='background:#f3f4f6;'><th style='text-align:left;padding:8px;border:1px solid #d1d5db;'>Field</th><th style='text-align:left;padding:8px;border:1px solid #d1d5db;'>Value</th></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Tenant Name</td><td style='padding:8px;border:1px solid #d1d5db;'>{encodedTenantName}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Registered Email</td><td style='padding:8px;border:1px solid #d1d5db;'>{encodedEmail}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Approved By</td><td style='padding:8px;border:1px solid #d1d5db;'>{encodedApprover}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Approved On</td><td style='padding:8px;border:1px solid #d1d5db;'>{DateTime.UtcNow:dd MMM yyyy HH:mm} UTC</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Plan</td><td style='padding:8px;border:1px solid #d1d5db;'>{encodedPlan}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Subscription</td><td style='padding:8px;border:1px solid #d1d5db;'>{encodedSubscription}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Trial End Date</td><td style='padding:8px;border:1px solid #d1d5db;'>{encodedTrialEnd}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Days Remaining</td><td style='padding:8px;border:1px solid #d1d5db;'>{encodedTrialRemaining}</td></tr>");
            sb.Append("</table>");
            sb.Append("<p>Your 45-day free trial is now active.</p>");
            if (hasLoginUrl)
            {
                sb.Append("<p>Sign in using the login link below:</p>");
                sb.Append($"<p><a href='{encodedLoginUrl}' style='color:#1d4ed8;font-weight:600;text-decoration:none;'>Login to Excel Laundry Services</a><br/><span style='color:#6b7280;font-size:12px;'>{encodedLoginUrl}</span></p>");
            }
            else
            {
                sb.Append("<p style='color:#b45309;'><strong>Login URL is currently unavailable.</strong> Please contact your administrator to get the correct sign-in link.</p>");
            }
            sb.Append("<p><strong>Getting started checklist</strong></p>");
            sb.Append("<ul style='margin-top:0;padding-left:20px;'>");
            sb.Append("<li>Complete your business and store settings.</li>");
            sb.Append("<li>Review and configure your laundry item prices.</li>");
            sb.Append("<li>Set up barcode and tag settings for garment tracking.</li>");
            sb.Append("<li>Create your first laundry order to validate your setup.</li>");
            sb.Append("</ul>");
            sb.Append("<p>If you need help, please contact LMS support.</p>");
            sb.Append("<p>Regards,<br/>Excel Laundry Services</p>");
            sb.Append("<p style='color:#6b7280;font-size:12px;'>This is an automated email. Please do not reply.</p>");
            sb.Append("</div>");

            var subject = "Excel Laundry Services - Tenant Approval Confirmation";
            var tenantIntegrationKey = string.IsNullOrWhiteSpace(tenant.TenantName)
                ? tenant.Email
                : tenant.TenantName;

            try
            {
                await SendMail(resolvedEmail, string.Empty, subject, sb.ToString(), tenant.TenantId, tenantIntegrationKey);
                return true;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to send tenant approval confirmation email to {Email} for TenantId={TenantId}", resolvedEmail, tenant.TenantId);
                return false;
            }
        }

        private string ResolveTenantLoginUrl()
        {
            var configuredUrl = _configuration?["TenantOnboarding:LoginUrl"]
                ?? _configuration?["Onboarding:LoginUrl"]
                ?? _configuration?["App:LoginUrl"]
                ?? _configuration?["AppSettings:LoginUrl"]
                ?? _configuration?["Website:LoginUrl"]
                ?? _configuration?["Urls:LoginUrl"]
                ?? _configuration?["Urls:WebAppBaseUrl"]
                ?? _configuration?["WebApp:BaseUrl"];

            var loginUrl = (configuredUrl ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(loginUrl))
            {
                _logger?.LogError("Approval email login URL is not configured. Set TenantOnboarding:LoginUrl (or equivalent login URL setting) in environment configuration.");
                return string.Empty;
            }

            if (!loginUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !loginUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                loginUrl = "https://" + loginUrl.TrimStart('/');
            }

            if (!Uri.TryCreate(loginUrl, UriKind.Absolute, out _))
            {
                _logger?.LogError("Approval email login URL is invalid: {LoginUrl}.", loginUrl);
                return string.Empty;
            }

            return loginUrl;
        }

        public async Task<ActionReturnType> CreateStoreUser(StoreUserDto model)
        {
            if (model == null || string.IsNullOrWhiteSpace(model.TenantEmail) || string.IsNullOrWhiteSpace(model.StoreCode)
                || string.IsNullOrWhiteSpace(model.Email) || string.IsNullOrWhiteSpace(model.Password))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Tenant email, store code, user email and password are required."
                });
            }

            var tenant = await GetTenantByEmailAsync(model.TenantEmail.Trim());
            if (tenant == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Tenant not found."
                });
            }

            var tenantStore = await GetTenantStoreByTenantIdAsync(tenant.TenantId);
            var storeCode = model.StoreCode.Trim();
            var normalizedEmail = model.Email.Trim();
            var normalizedEmailLower = normalizedEmail.ToLower();
            if (tenantStore == null || tenantStore.Storecodes == null || !tenantStore.Storecodes.Any(s => string.Equals(s, storeCode, StringComparison.OrdinalIgnoreCase)))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Store code does not belong to tenant."
                });
            }

            var existing = await _unitOfWork.DbContext.StoreUsers
                .FirstOrDefaultAsync(x => x.Email != null
                    && x.Email.ToLower() == normalizedEmailLower
                    && x.TenantId == tenant.TenantId
                    && x.StoreCode == storeCode);
            if (existing != null)
            {
                if (!PasswordHasher.Verify(existing.Password, model.Password, out _))
                {
                    return ActionSet.ActionReturnType(HttpStatusCode.Conflict, new IOResponse
                    {
                        StatusCode = "409",
                        Message = "Store user already assigned to this store with a different password."
                    });
                }

                return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
                {
                    StatusCode = "200",
                    Message = "Store user already assigned to this store."
                });
            }

            var existingByEmailDifferentTenant = await _unitOfWork.DbContext.StoreUsers
                .AnyAsync(x => x.Email != null
                    && x.Email.ToLower() == normalizedEmailLower
                    && x.TenantId != tenant.TenantId);

            if (existingByEmailDifferentTenant)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.Conflict, new IOResponse
                {
                    StatusCode = "409",
                    Message = "Store user email already exists under another tenant."
                });
            }

            var existingByEmailSameTenant = await _unitOfWork.DbContext.StoreUsers
                .Where(x => x.Email != null
                    && x.Email.ToLower() == normalizedEmailLower
                    && x.TenantId == tenant.TenantId)
                .OrderBy(x => x.CreatedDate)
                .FirstOrDefaultAsync();

            if (existingByEmailSameTenant != null && !PasswordHasher.Verify(existingByEmailSameTenant.Password, model.Password, out _))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.Conflict, new IOResponse
                {
                    StatusCode = "409",
                    Message = "Store user email already exists for this tenant with a different password."
                });
            }

            var entity = new StoreUserEntity
            {
                TenantId = tenant.TenantId,
                StoreCode = storeCode,
                Email = normalizedEmail,
                Password = existingByEmailSameTenant != null ? existingByEmailSameTenant.Password : PasswordHasher.Hash(model.Password),
                Role = string.IsNullOrWhiteSpace(model.Role) ? "StoreUser" : model.Role.Trim(),
                IsActive = model.IsActive,
                CreatedDate = DateTime.UtcNow,
                CreatedBy = string.IsNullOrWhiteSpace(model.CreatedBy) ? model.TenantEmail : model.CreatedBy.Trim()
            };

            _unitOfWork.DbContext.StoreUsers.Add(entity);
            await _unitOfWork.SaveChangesAsync();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = "Store user created successfully."
            });
        }

        public async Task<ActionReturnType> GetStoreUsers(string tenantEmail, string storeCode)
        {
            if (string.IsNullOrWhiteSpace(tenantEmail) || string.IsNullOrWhiteSpace(storeCode))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Tenant email and store code are required."
                });
            }

            var tenant = await GetTenantByEmailAsync(tenantEmail.Trim());
            if (tenant == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Tenant not found."
                });
            }

            var users = await _unitOfWork.DbContext.StoreUsers
                .Where(x => x.TenantId == tenant.TenantId && x.StoreCode == storeCode)
                .Select(x => new
                {
                    x.Email,
                    x.Role,
                    x.IsActive,
                    x.CreatedDate,
                    x.StoreCode
                })
                .ToListAsync();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new
            {
                StatusCode = "200",
                Message = string.Empty,
                Users = users
            });
        }

        public async Task<ActionReturnType> SetStoreUserActiveStatus(string tenantEmail, string storeCode, string userEmail, bool isActive)
        {
            if (string.IsNullOrWhiteSpace(tenantEmail)
                || string.IsNullOrWhiteSpace(storeCode)
                || string.IsNullOrWhiteSpace(userEmail))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Tenant email, store code and user email are required."
                });
            }

            var tenant = await GetTenantByEmailAsync(tenantEmail.Trim());
            if (tenant == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Tenant not found."
                });
            }

            var normalizedStoreCode = storeCode.Trim();
            var normalizedUserEmail = userEmail.Trim();

            var existingUser = await _unitOfWork.DbContext.StoreUsers.FirstOrDefaultAsync(x =>
                x.TenantId == tenant.TenantId
                && x.StoreCode == normalizedStoreCode
                && x.Email == normalizedUserEmail);

            if (existingUser == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Store user not found."
                });
            }

            if (existingUser.IsActive == isActive)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
                {
                    StatusCode = "200",
                    Message = isActive ? "Store user is already active." : "Store user is already inactive."
                });
            }

            existingUser.IsActive = isActive;
            await _unitOfWork.SaveChangesAsync();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Message = isActive ? "Store user activated successfully." : "Store user deactivated successfully."
            });
        }

        public async Task<ActionReturnType> GetStoreConfiguration(string tenantEmail, string storeCode)
        {
            // tenantEmail is required; storeCode may be empty string (or omitted) to indicate tenant-level configuration
            if (string.IsNullOrWhiteSpace(tenantEmail))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Tenant email is required. Store code may be empty for tenant-level configuration."
                });
            }

            storeCode ??= string.Empty;

            var tenant = await GetTenantByEmailAsync(tenantEmail.Trim());
            if (tenant == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Tenant not found."
                });
            }

            var normalizedStoreCode = storeCode.Trim();
            var config = await _unitOfWork.DbContext.StoreConfigurations.FirstOrDefaultAsync(x =>
                x.TenantId == tenant.TenantId && x.StoreCode == normalizedStoreCode);

            if (config == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Email = tenantEmail,
                    Message = "Store configuration not found."
                });
            }

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Email = tenantEmail,
                Storecodes = new List<string> { normalizedStoreCode },
                // Prefer dedicated currency columns as authoritative at runtime; fall back to values embedded in JSON for legacy rows.
                ConfigurationJson = BuildConfigurationJsonWithCurrencyOverrides(config),
                Message = string.Empty
            });
        }

        // Merge dedicated currency columns into ConfigurationJson for runtime consumers.
        private static string BuildConfigurationJsonWithCurrencyOverrides(StoreConfigurationEntity config)
        {
            try
            {
                var j = string.IsNullOrWhiteSpace(config.ConfigurationJson)
                    ? new JObject()
                    : JObject.Parse(config.ConfigurationJson);

                if (!string.IsNullOrWhiteSpace(config.CurrencyCode)) j["CurrencyCode"] = config.CurrencyCode;
                if (!string.IsNullOrWhiteSpace(config.CurrencySymbol)) j["CurrencySymbol"] = config.CurrencySymbol;
                if (!string.IsNullOrWhiteSpace(config.CurrencyLocale)) j["CurrencyLocale"] = config.CurrencyLocale;
                if (config.CurrencyDecimalDigits.HasValue) j["CurrencyDecimalDigits"] = config.CurrencyDecimalDigits.Value;

                return j.ToString(Newtonsoft.Json.Formatting.None);
            }
            catch
            {
                // On parse error, fall back to raw JSON to avoid breaking API contract.
                return config.ConfigurationJson ?? string.Empty;
            }
        }

        public async Task<ActionReturnType> NewStoreConfiguration(NewStoreConfigurationDto model)
        {
            // Allow storeCode to be empty string for tenant-level configuration; require tenant email and configuration JSON
            if (model == null || string.IsNullOrWhiteSpace(model.TenantEmail) || model.StoreCode == null || string.IsNullOrWhiteSpace(model.ConfigurationJson))
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse
                {
                    StatusCode = "400",
                    Message = "Tenant email and configuration are required. Store code may be empty for tenant-level configuration."
                });
            }

            var normalizedTenantEmail = model.TenantEmail.Trim();
            var normalizedStoreCode = model.StoreCode.Trim();
            var tenant = await GetTenantByEmailAsync(normalizedTenantEmail);
            if (tenant == null)
            {
                return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse
                {
                    StatusCode = "404",
                    Message = "Tenant not found."
                });
            }

            var utcNow = DateTime.UtcNow;
            var updatedBy = string.IsNullOrWhiteSpace(model.UpdatedBy) ? normalizedTenantEmail : model.UpdatedBy.Trim();

            var existing = await _unitOfWork.DbContext.StoreConfigurations.FirstOrDefaultAsync(x =>
                x.TenantId == tenant.TenantId && x.StoreCode == normalizedStoreCode);

            if (existing == null)
            {
                existing = new StoreConfigurationEntity
                {
                    TenantId = tenant.TenantId,
                    StoreCode = normalizedStoreCode,
                    ConfigurationJson = model.ConfigurationJson,
                    // Extract currency values from supplied JSON (best-effort). Missing values remain null.
                    CurrencyCode = null,
                    CurrencySymbol = null,
                    CurrencyLocale = null,
                    CurrencyDecimalDigits = null,
                    CreatedDate = utcNow,
                    CreatedBy = updatedBy,
                    ModifiedDate = utcNow,
                    ModifiedBy = updatedBy
                };

                // parse JSON for currency override
                try
                {
                    var j = JObject.Parse(model.ConfigurationJson ?? string.Empty);
                    var cc = j["CurrencyCode"]?.ToString(); if (!string.IsNullOrWhiteSpace(cc)) existing.CurrencyCode = cc;
                    var cs = j["CurrencySymbol"]?.ToString(); if (!string.IsNullOrWhiteSpace(cs)) existing.CurrencySymbol = cs;
                    var cl = j["CurrencyLocale"]?.ToString(); if (!string.IsNullOrWhiteSpace(cl)) existing.CurrencyLocale = cl;
                    if (j["CurrencyDecimalDigits"] != null && int.TryParse(j["CurrencyDecimalDigits"].ToString(), out var digs)) existing.CurrencyDecimalDigits = digs;
                }
                catch { }

                _unitOfWork.DbContext.StoreConfigurations.Add(existing);
            }
            else
            {
                existing.ConfigurationJson = MergePreservedConfigurationProperties(
                    existing.ConfigurationJson,
                    model.ConfigurationJson,
                    "StoreAdminEmail",
                    "StoreManagerEmail",
                    "ProcessingTeamEmail");
                // update dedicated currency columns if present in the incoming JSON
                try
                {
                    var j = JObject.Parse(model.ConfigurationJson ?? string.Empty);
                    var cc = j["CurrencyCode"]?.ToString(); if (!string.IsNullOrWhiteSpace(cc)) existing.CurrencyCode = cc;
                    var cs = j["CurrencySymbol"]?.ToString(); if (!string.IsNullOrWhiteSpace(cs)) existing.CurrencySymbol = cs;
                    var cl = j["CurrencyLocale"]?.ToString(); if (!string.IsNullOrWhiteSpace(cl)) existing.CurrencyLocale = cl;
                    if (j["CurrencyDecimalDigits"] != null && int.TryParse(j["CurrencyDecimalDigits"].ToString(), out var digs)) existing.CurrencyDecimalDigits = digs;
                }
                catch { }
                existing.ModifiedDate = utcNow;
                existing.ModifiedBy = updatedBy;
            }

            await _unitOfWork.SaveChangesAsync();

            return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
            {
                StatusCode = "200",
                Email = normalizedTenantEmail,
                Storecodes = new List<string> { normalizedStoreCode },
                ConfigurationJson = model.ConfigurationJson,
                Message = "Store configuration saved successfully."
            });
        }

        private static string MergePreservedConfigurationProperties(string existingJson, string incomingJson, params string[] propertyNames)
        {
            try
            {
                var existing = JObject.Parse(existingJson ?? string.Empty);
                var incoming = JObject.Parse(incomingJson ?? string.Empty);

                foreach (var propertyName in propertyNames ?? Array.Empty<string>())
                {
                    var incomingValue = incoming[propertyName];
                    if (incomingValue == null || incomingValue.Type == JTokenType.Null)
                    {
                        var existingValue = existing[propertyName];
                        if (existingValue != null && existingValue.Type != JTokenType.Null)
                        {
                            incoming[propertyName] = existingValue.DeepClone();
                        }
                    }
                }

                return incoming.ToString(Newtonsoft.Json.Formatting.None);
            }
            catch
            {
                return incomingJson;
            }
        }

        public async Task<ActionReturnType> ForgotPassword(string eMail)
        {
            if (!string.IsNullOrEmpty(eMail))
            {
                var tenantregistryresult = await GetTenantByEmailAsync(eMail);
                if (tenantregistryresult == null)
                    return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_LOGIN_MESSAGE });
                string tenantId = tenantregistryresult.TenantId;
                var tenantstoreinforesult = await GetTenantStoreByTenantIdAsync(tenantId);
                if (tenantstoreinforesult != null)
                {
                    string password = string.Empty;
                    password = Utility.encode(eMail, 8);

                    tenantstoreinforesult.IsPasswordChanged = false;
                    tenantstoreinforesult.Password = PasswordHasher.Hash(password);
                    await _unitOfWork.SaveChangesAsync();
                     await SendEmailToChangePasswordAsync(eMail, password);

                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATAFOUND_CHANGEPASSWORDSUCCESS_MESSAGE });
                }
                else
                {
                    return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_TENANT_NOT_FOUND });
                }
            }
            else
            {
                return ActionSet.ActionReturnType(HttpStatusCode.BadRequest, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_TENANT_NOT_FOUND });
            }
        }

        public async Task<ActionReturnType> TenantProfileDetails(string eMail)
        {
            if (!string.IsNullOrEmpty(eMail))
            {
                var tenantregistryresult = await GetTenantByEmailAsync(eMail);
                if (tenantregistryresult == null)
                    return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse { StatusCode = "404", Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_EMAIL_MESSAGE });
                else
                {
                    var defaultProfile = CountryCurrencyMapping.Resolve(tenantregistryresult.CountryCode, tenantregistryresult.Country);
                    var effectiveTimeZone = ResolveEffectiveTimeZoneIana(tenantregistryresult);
                    var effectiveDialingCode = !string.IsNullOrWhiteSpace(tenantregistryresult.PhoneDialingCode)
                        ? NormalizeDialingCode(tenantregistryresult.PhoneDialingCode)
                        : NormalizeDialingCode(defaultProfile?.DialingCode);

                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
                    {
                        StatusCode = "200",
                        Address = tenantregistryresult.Address,
                        Country = tenantregistryresult.Country,
                        CountryCode = tenantregistryresult.CountryCode,
                        PhoneNumber = tenantregistryresult.PhoneNumber,
                        PhoneDialingCode = effectiveDialingCode,
                        TimeZoneIana = effectiveTimeZone,
                        CurrencyCode = defaultProfile?.CurrencyCode,
                        CurrencySymbol = defaultProfile?.CurrencySymbol,
                        Email = eMail,
                        TenantName = tenantregistryresult.TenantName,
                        CreatedDate = tenantregistryresult.CreatedDate,
                        PlanCode = tenantregistryresult.PlanCode,
                        SubscriptionStatus = tenantregistryresult.SubscriptionStatus,
                        TrialEndUtc = tenantregistryresult.TrialEndUtc,
                        Message = IdentityValidationMessage.IDENTITY_DATAFOUND_EMAIL_MESSAGE
                    });
                }
            }
            return ActionSet.ActionReturnType(HttpStatusCode.InternalServerError, new IOResponse { StatusCode = "500", Email = "", Message = IdentityValidationMessage.IDENTITY_LOGINTENANT_ERROR_MESSAGE });
        }


        public async Task<ActionReturnType> ChangePassword(string eMail, string oldPassword, string newPassword)
        {
            if (!string.IsNullOrEmpty(eMail) && !string.IsNullOrEmpty(oldPassword) && !string.IsNullOrEmpty(newPassword))
            {
                // Super admins are not tenants, so they are handled before the tenant lookup.
                var superAdminEmail = eMail.Trim();
                var normalizedSuperAdminEmail = superAdminEmail.ToLower();
                var superAdmin = await _unitOfWork.DbContext.SuperAdmins
                    .FirstOrDefaultAsync(sa => sa.IsActive
                        && sa.Email != null
                        && sa.Email.ToLower() == normalizedSuperAdminEmail);

                if (superAdmin != null)
                {
                    if (superAdmin.IsPasswordChanged)
                    {
                        return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATAFOUND_PASSWORDALREADYCHANGED_MESSAGE });
                    }

                    if (!PasswordHasher.Verify(superAdmin.Password, oldPassword.Trim()))
                    {
                        return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_LOGIN_MESSAGE });
                    }

                    superAdmin.IsPasswordChanged = true;
                    superAdmin.Password = PasswordHasher.Hash(newPassword);
                    await _unitOfWork.SaveChangesAsync();
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATAFOUND_PASSWORDCHANGESUCCESS_MESSAGE });
                }

                var tenantregistryresult = await GetTenantByEmailAsync(eMail);
                if (tenantregistryresult == null)
                    return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_LOGIN_MESSAGE });
                string tenantId = tenantregistryresult.TenantId;
                var tenantstoreinforesult = await GetTenantStoreByTenantIdAsync(tenantId);
                if (tenantstoreinforesult != null && tenantstoreinforesult.IsPasswordChanged == false
                    && PasswordHasher.Verify(tenantstoreinforesult.Password, oldPassword.Trim()))
                {
                    tenantstoreinforesult.IsPasswordChanged = true;
                    tenantstoreinforesult.Password = PasswordHasher.Hash(newPassword);
                        await _unitOfWork.SaveChangesAsync();
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATAFOUND_PASSWORDCHANGESUCCESS_MESSAGE });
                }
                else if (tenantstoreinforesult != null && tenantstoreinforesult.IsPasswordChanged == true)
                {
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATAFOUND_PASSWORDALREADYCHANGED_MESSAGE });
                }
            }
            else
            {
                return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { Email = eMail, Message = IdentityValidationMessage.IDENTITY_TENANTPASSWORDDATA_NOT_FOUND });
            }
            return ActionSet.ActionReturnType(HttpStatusCode.InternalServerError, new IOResponse { Email = "", Message = IdentityValidationMessage.IDENTITY_LOGINTENANT_ERROR_MESSAGE });
        }

        private async Task<bool> CreateTenantUserInfoAsync(TenantDto tenantDto, string tenantid)
        {
            string password = string.Empty;
            password = Utility.encode(tenantDto.Email, 8);
            TenantStoreInfoEntity TenantStoreInfoEntity = new TenantStoreInfoEntity();
            TenantStoreInfoEntity.TenantId = tenantid;
            TenantStoreInfoEntity.Name = tenantDto.TenantName;
            TenantStoreInfoEntity.Status = "InActive";
            TenantStoreInfoEntity.IsPasswordChanged = false;
            TenantStoreInfoEntity.Password = PasswordHasher.Hash(password);
            List<string> storeCodes = new List<string>();
            for (int i = 0; i < tenantDto.NoOfStores; i++)
            {
                string code = Utility.GenerateStoreCode(3);
                storeCodes.Add(code);
            }
            TenantStoreInfoEntity.Storecodes = storeCodes;
            // Resolve tenant-level currency defaults from incoming DTO or fall back to country mapping
            var providedCurrencyCode = tenantDto.CurrencyCode?.Trim();
            var providedCurrencySymbol = tenantDto.CurrencySymbol?.Trim();
            var providedCurrencyLocale = tenantDto.CurrencyLocale?.Trim();
            int? providedCurrencyDigits = tenantDto.CurrencyDecimalDigits;

            var defaultCfg = CountryCurrencyMapping.Resolve(tenantDto.CountryCode, tenantDto.Country);
            TenantStoreInfoEntity.CurrencyCode = string.IsNullOrWhiteSpace(providedCurrencyCode) ? defaultCfg?.CurrencyCode : providedCurrencyCode;
            TenantStoreInfoEntity.CurrencySymbol = string.IsNullOrWhiteSpace(providedCurrencySymbol) ? defaultCfg?.CurrencySymbol : providedCurrencySymbol;
            TenantStoreInfoEntity.CurrencyLocale = string.IsNullOrWhiteSpace(providedCurrencyLocale) ? defaultCfg?.CurrencyLocale : providedCurrencyLocale;
            TenantStoreInfoEntity.CurrencyDecimalDigits = providedCurrencyDigits ?? defaultCfg?.DecimalDigits;

            _unitOfWork.DbContext.TenantStoreInfos.Add(TenantStoreInfoEntity);
            await _unitOfWork.SaveChangesAsync();
            // Send registration email in the background so slow mail servers do not delay
            // or time out the API response. Do not await the send here -- log failures
            // asynchronously. Returning true indicates the registration completed and
            // the email delivery is being attempted in the background.
            _ = Task.Run(async () =>
            {
                try
                {
                    var isRegistrationMailSent = await SendEmailToRegisterTenantAsync(tenantDto.Email, password, storeCodes, tenantDto.TenantName, tenantid);
                    if (!isRegistrationMailSent)
                    {
                        _logger?.LogWarning("Tenant {TenantId} registered but registration email was not delivered to {Email}.", tenantid, tenantDto?.Email);
                    }
                }
                catch (Exception ex)
                {
                    // Failures while sending mail should not affect the registration flow.
                    _logger?.LogError(ex, "Background email send failed for tenant {TenantId} to {Email}.", tenantid, tenantDto?.Email);
                }
            });

            return true;
        }
        private async Task<bool> SendEmailToChangePasswordAsync(string eMail, string password)
        {
            var displayName = string.IsNullOrWhiteSpace(eMail)
                ? "Tenant"
                : eMail.Split('@')[0].Replace('.', ' ').Replace('_', ' ');

            StringBuilder sb = new StringBuilder();
            sb.Append("<div style='font-family:Segoe UI,Arial,sans-serif;color:#1f2937;font-size:14px;line-height:1.5;'>");
            sb.Append($"<p>Dear <strong>{System.Net.WebUtility.HtmlEncode(displayName)}</strong>,</p>");
            sb.Append("<p>Your password reset request has been processed successfully.</p>");
            sb.Append("<p><strong>Account Details</strong></p>");
            sb.Append("<table style='border-collapse:collapse;border:1px solid #d1d5db;min-width:480px;'>");
            sb.Append("<tr style='background:#f3f4f6;'><th style='text-align:left;padding:8px;border:1px solid #d1d5db;'>Field</th><th style='text-align:left;padding:8px;border:1px solid #d1d5db;'>Value</th></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Registered Email</td><td style='padding:8px;border:1px solid #d1d5db;'>{System.Net.WebUtility.HtmlEncode(eMail)}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Temporary Password</td><td style='padding:8px;border:1px solid #d1d5db;'>{System.Net.WebUtility.HtmlEncode(password)}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Generated On</td><td style='padding:8px;border:1px solid #d1d5db;'>{DateTime.UtcNow:dd/MM/yyyy HH:mm} UTC</td></tr>");
            sb.Append("</table>");
            sb.Append("<p>Please sign in and change your password immediately for security.</p>");
            sb.Append("<p>If this request was not initiated by you, contact LMS support right away.</p>");
            sb.Append("<p>Regards,<br/>LMS Support Team</p>");
            sb.Append("<p style='color:#6b7280;font-size:12px;'>This is an automated email. Please do not reply.</p>");
            sb.Append("</div>");

            var configuredAlertSubject = _mailConfiguration?.AlertMailSubject;
            string ReportSubject = string.IsNullOrWhiteSpace(configuredAlertSubject) || IsLegacySubject(configuredAlertSubject)
                ? "LMS Password Reset Notification"
                : configuredAlertSubject.Trim();
            string ReportBody = sb.ToString();
            string FileName = string.Empty;

            string tenantId = null;
            string tenantIntegrationKey = null;
            try
            {
                var tenant = await GetTenantByEmailAsync(eMail);
                tenantId = tenant?.TenantId;
                tenantIntegrationKey = string.IsNullOrWhiteSpace(tenant?.TenantName)
                    ? tenant?.Email
                    : tenant.TenantName;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Unable to resolve tenant context for password reset email to {Email}. Falling back to default mail configuration.", eMail);
            }

            try
            {
                await SendMail(eMail, FileName, ReportSubject, ReportBody, tenantId, tenantIntegrationKey);
                return true;
            }
            catch (Exception ex)
            {
                // Mail delivery must not fail the password reset itself. Log for diagnostics.
                _logger?.LogError(ex, "Failed to send change-password email to {Email}", eMail);
                return false;
            }
        }
        private async Task<bool> SendEmailToRegisterTenantAsync(string eMail, string password, List<string> storeCodes, string tenantName, string tenantId)
        {
            storeCodes ??= new List<string>();
            var resolvedTenantName = string.IsNullOrWhiteSpace(tenantName) ? "Tenant" : tenantName.Trim();

            StringBuilder sb = new StringBuilder();
            sb.Append("<div style='font-family:Segoe UI,Arial,sans-serif;color:#1f2937;font-size:14px;line-height:1.5;'>");
            sb.Append($"<p>Dear <strong>{System.Net.WebUtility.HtmlEncode(resolvedTenantName)}</strong>,</p>");
            sb.Append("<p>Your tenant registration has been completed successfully.</p>");
            sb.Append("<p><strong>Registration Details</strong></p>");
            sb.Append("<table style='border-collapse:collapse;border:1px solid #d1d5db;min-width:520px;'>");
            sb.Append("<tr style='background:#f3f4f6;'><th style='text-align:left;padding:8px;border:1px solid #d1d5db;'>Field</th><th style='text-align:left;padding:8px;border:1px solid #d1d5db;'>Value</th></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Tenant Name</td><td style='padding:8px;border:1px solid #d1d5db;'>{System.Net.WebUtility.HtmlEncode(resolvedTenantName)}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Registered Email</td><td style='padding:8px;border:1px solid #d1d5db;'>{System.Net.WebUtility.HtmlEncode(eMail)}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Temporary Password</td><td style='padding:8px;border:1px solid #d1d5db;'>{System.Net.WebUtility.HtmlEncode(password)}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Store Count</td><td style='padding:8px;border:1px solid #d1d5db;'>{storeCodes.Count}</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Store Codes</td><td style='padding:8px;border:1px solid #d1d5db;'>{System.Net.WebUtility.HtmlEncode(string.Join(", ", storeCodes))}</td></tr>");
            sb.Append("<tr><td style='padding:8px;border:1px solid #d1d5db;'>Status</td><td style='padding:8px;border:1px solid #d1d5db;'>Inactive</td></tr>");
            sb.Append($"<tr><td style='padding:8px;border:1px solid #d1d5db;'>Registration Date</td><td style='padding:8px;border:1px solid #d1d5db;'>{DateTime.UtcNow:dd/MM/yyyy HH:mm} UTC</td></tr>");
            sb.Append("</table>");
            sb.Append("<p>Please sign in and change your password on first login.</p>");
            sb.Append("<p>If you need assistance, please contact LMS support.</p>");
            sb.Append("<p>Regards,<br/>LMS Support Team</p>");
            sb.Append("<p style='color:#6b7280;font-size:12px;'>This is an automated email. Please do not reply.</p>");
            sb.Append("</div>");

            string ReportSubject = string.IsNullOrWhiteSpace(_mailSubject) || IsLegacySubject(_mailSubject)
                ? "Welcome to LMS - Tenant Registration Successful"
                : _mailSubject.Trim();
            string ReportBody = sb.ToString();
            string FileName = string.Empty;
            try
            {
                await SendMail(eMail, FileName, ReportSubject, ReportBody);
                return true;
            }
            catch (Exception ex)
            {
                // Mail delivery failure should not break tenant registration.
                _logger?.LogError(ex, "Failed to send tenant registration email to {Email}. StoreCodes: {StoreCodes}", eMail, string.Join(",", storeCodes ?? new List<string>()));
                return false;
            }
        }
        public async Task SendMail(string eMail, string successFile, string subject, string body, string tenantId = null, string tenantEmail = null)
        {
            await _tenantEmailService.SendMailAsync(eMail, subject, body, tenantId, tenantEmail);
        }

        private static string EnsureStandardSupportFooter(string htmlBody)
        {
            var body = htmlBody ?? string.Empty;
            if (body.IndexOf("data-els-support-footer", StringComparison.OrdinalIgnoreCase) >= 0
                || (body.IndexOf("mailto:techforgeacademydev@gmail.com", StringComparison.OrdinalIgnoreCase) >= 0
                    && body.IndexOf("https://wa.me/919059261259", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return body;
            }

            var hasHelpLine = body.IndexOf("If you need help, please contact LMS support.", StringComparison.OrdinalIgnoreCase) >= 0;
            var sb = new StringBuilder(body.TrimEnd());
            sb.Append("<div data-els-support-footer='true' style='margin-top:16px;padding-top:12px;border-top:1px solid #e5e7eb;font-family:Segoe UI,Arial,sans-serif;color:#1f2937;font-size:14px;line-height:1.6;'>");
            sb.Append("<p style='margin:0 0 8px;font-weight:600;'>Contact Support</p>");
            sb.Append("<p style='margin:0 0 4px;'>Email: <a href='mailto:techforgeacademydev@gmail.com' style='color:#1d4ed8;text-decoration:none;'>techforgeacademydev@gmail.com</a></p>");
            sb.Append("<p style='margin:0 0 4px;'>WhatsApp: <a href='https://wa.me/919059261259' style='color:#1d4ed8;text-decoration:none;'>+91 90592 61259</a></p>");
            sb.Append("<p style='margin:0;'>Website: <a href='https://els.techforgedev.in/' style='color:#1d4ed8;text-decoration:none;'>https://els.techforgedev.in/</a></p>");
            if (!hasHelpLine)
            {
                sb.Append("<p style='margin:10px 0 0;'>If you need help, please contact LMS support.</p>");
            }
            sb.Append("</div>");

            return sb.ToString();
        }

        private sealed class EffectiveMailSettings
        {
            public string Host { get; set; }
            public int Port { get; set; }
            public bool? EnableSsl { get; set; }
            public string FromAddress { get; set; }
            public string Username { get; set; }
            public string Password { get; set; }
        }

        private async Task<EffectiveMailSettings> ResolveTenantMailConfigurationAsync(string tenantId, string tenantEmail)
        {
            var defaults = new EffectiveMailSettings
            {
                Host = _mailConfiguration.SmtpServer,
                Port = _mailConfiguration.Port,
                EnableSsl = _mailConfiguration.EnableSsl,
                FromAddress = string.IsNullOrWhiteSpace(_mailFrom) ? _mailConfiguration.MailFrom : _mailFrom,
                Username = _mailConfiguration.Username,
                Password = _mailConfiguration.Password
            };

            var candidateTenantNames = new List<string>();

            void addTenantNameCandidate(string value)
            {
                var normalized = value?.Trim();
                if (string.IsNullOrWhiteSpace(normalized))
                {
                    return;
                }

                if (!candidateTenantNames.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                {
                    candidateTenantNames.Add(normalized);
                }
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(tenantId))
                {
                    var tenant = await _unitOfWork.DbContext.Tenants
                        .Where(t => t.TenantId == tenantId)
                        .Select(t => new { t.TenantName, t.Email })
                        .FirstOrDefaultAsync();

                    addTenantNameCandidate(tenant?.TenantName);
                    addTenantNameCandidate(tenant?.Email);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogDebug(ex, "Unable to resolve tenant record by TenantId {TenantId} while loading tenant SMTP integration.", tenantId);
            }

            // Keep email as a fallback key only after tenant-record-based keys.
            addTenantNameCandidate(tenantEmail);

            if (candidateTenantNames.Count == 0)
            {
                return defaults;
            }

            string encryptedPayload = null;
            try
            {
                var connection = _unitOfWork.DbContext.Database.GetDbConnection();
                if (connection.State != ConnectionState.Open)
                {
                    await connection.OpenAsync();
                }

                foreach (var candidateTenantName in candidateTenantNames)
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = @"
SELECT TOP (1) [EncryptedSettingsJson]
FROM [dbo].[TenantIntegrationSettings]
WHERE [TenantName] = @tenantName
  AND [Category] = 'Email'
  AND (ISNULL([ProviderKey], '') = '' OR [ProviderKey] = 'smtp')
  AND [IsEnabled] = 1
ORDER BY CASE WHEN ISNULL([StoreCode], '') = '' THEN 0 ELSE 1 END, [ModifiedDate] DESC";

                    var tenantNameParam = command.CreateParameter();
                    tenantNameParam.ParameterName = "@tenantName";
                    tenantNameParam.Value = candidateTenantName;
                    command.Parameters.Add(tenantNameParam);

                    var obj = await command.ExecuteScalarAsync();
                    encryptedPayload = obj?.ToString();
                    if (!string.IsNullOrWhiteSpace(encryptedPayload))
                    {
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is SqlException sqlEx && sqlEx.Number == 208)
            {
                _logger?.LogDebug("TenantIntegrationSettings table not found while resolving tenant email integration. Falling back to global MailConfiguration.");
                return defaults;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Unable to resolve tenant email integration settings. Falling back to global MailConfiguration. TenantId: {TenantId}", tenantId);
                return defaults;
            }

            if (string.IsNullOrWhiteSpace(encryptedPayload))
            {
                return defaults;
            }

            try
            {
                var decrypted = DecryptIntegrationPayload(encryptedPayload);
                if (string.IsNullOrWhiteSpace(decrypted))
                {
                    return defaults;
                }

                using var json = JsonDocument.Parse(decrypted);
                var root = json.RootElement;
                var publicObj = root.TryGetProperty("Public", out var pub) ? pub : default;
                var secretObj = root.TryGetProperty("Secret", out var sec) ? sec : default;

                static string getValue(JsonElement element, string key)
                {
                    if (element.ValueKind != JsonValueKind.Object)
                    {
                        return null;
                    }

                    foreach (var property in element.EnumerateObject())
                    {
                        if (string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase))
                        {
                            return property.Value.GetString()?.Trim();
                        }
                    }

                    return null;
                }

                var host = getValue(publicObj, "Host");
                var portText = getValue(publicObj, "Port");
                var from = getValue(publicObj, "From");
                var sslText = getValue(publicObj, "EnableSsl");
                var user = getValue(secretObj, "Username");
                var pass = getValue(secretObj, "Password");

                if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
                {
                    return defaults;
                }

                var resolved = new EffectiveMailSettings
                {
                    Host = string.IsNullOrWhiteSpace(host) ? defaults.Host : host,
                    Port = int.TryParse(portText, out var p) ? p : (defaults.Port > 0 ? defaults.Port : 587),
                    FromAddress = string.IsNullOrWhiteSpace(from) ? defaults.FromAddress : from,
                    Username = user,
                    Password = pass,
                    EnableSsl = string.IsNullOrWhiteSpace(sslText)
                        ? defaults.EnableSsl
                        : !string.Equals(sslText, "false", StringComparison.OrdinalIgnoreCase)
                };

                return resolved;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Tenant email integration payload parsing failed. Falling back to global MailConfiguration. TenantId: {TenantId}", tenantId);
                return defaults;
            }
        }

        private string DecryptIntegrationPayload(string encryptedText)
        {
            if (string.IsNullOrWhiteSpace(encryptedText) || !encryptedText.Contains(':'))
            {
                return null;
            }

            var parts = encryptedText.Split(':');
            if (parts.Length != 2)
            {
                return null;
            }

            var iv = Convert.FromBase64String(parts[0]);
            var cipherBytes = Convert.FromBase64String(parts[1]);

            using var aes = Aes.Create();
            aes.Key = BuildTenantIntegrationEncryptionKey();
            aes.IV = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            var decryptor = aes.CreateDecryptor(aes.Key, aes.IV);
            var plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
            return Encoding.UTF8.GetString(plainBytes);
        }

        private byte[] BuildTenantIntegrationEncryptionKey()
        {
            var keyMaterial = _configuration?["IntegrationSettings:EncryptionKey"];
            if (string.IsNullOrWhiteSpace(keyMaterial))
            {
                keyMaterial = _configuration?.GetConnectionString("MasterDb")
                    ?? _configuration?.GetConnectionString("IdentityDb")
                    ?? string.Empty;
            }

            using var sha256 = SHA256.Create();
            return sha256.ComputeHash(Encoding.UTF8.GetBytes(keyMaterial));
        }


        public async Task<ActionReturnType> CheckTenantEmail(string eMail)
        {
            if (!string.IsNullOrEmpty(eMail))
            {
                var tenantregistryresult = await GetTenantByEmailAsync(eMail);
                if (tenantregistryresult == null)
                    return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse { StatusCode = "404", Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_EMAIL_MESSAGE });
                else
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATAFOUND_EMAIL_MESSAGE });
            }
            return ActionSet.ActionReturnType(HttpStatusCode.InternalServerError, new IOResponse { StatusCode = "500", Email = "", Message = IdentityValidationMessage.IDENTITY_LOGINTENANT_ERROR_MESSAGE });
        }

        public async Task<ActionReturnType> GetTenantStoreDetails(string eMail)
        {
            if (!string.IsNullOrEmpty(eMail))
            {
                // Super admins own no stores. Without this they look identical to a store user
                // (empty store list), so the login screen must be told the real role.
                var superAdminEmail = eMail.Trim();
                var normalizedSuperAdminEmail = superAdminEmail.ToLower();
                var isSuperAdmin = await _unitOfWork.DbContext.SuperAdmins
                    .AnyAsync(sa => sa.IsActive
                        && sa.Email != null
                        && sa.Email.ToLower() == normalizedSuperAdminEmail);

                if (isSuperAdmin)
                {
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = eMail, Storecodes = new List<string>(), UserRole = "SuperAdmin" });
                }

                var tenantregistryresult = await GetTenantByEmailAsync(eMail);
                if (tenantregistryresult == null)
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_EMAIL_MESSAGE, Storecodes = new List<string>() });

                if (!TenantApprovalStatus.IsApproved(tenantregistryresult.ApprovalStatus))
                {
                    var isRejected = string.Equals(tenantregistryresult.ApprovalStatus, TenantApprovalStatus.Rejected, StringComparison.OrdinalIgnoreCase);
                    return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse
                    {
                        StatusCode = "403",
                        Email = eMail,
                        Message = isRejected ? TenantRejectedMessage : TenantPendingApprovalMessage,
                        Storecodes = new List<string>()
                    });
                }

                string tenantId = tenantregistryresult.TenantId;
                var tenantstoreinforesult = await GetTenantStoreByTenantIdAsync(tenantId);
                if (tenantstoreinforesult == null)
                {
                    var generatedStores = new List<string>();
                    var storeCount = tenantregistryresult.NoOfStores > 0 ? tenantregistryresult.NoOfStores : 1;

                    for (int i = 0; i < storeCount; i++)
                    {
                        generatedStores.Add(Utility.GenerateStoreCode(3));
                    }

                    tenantstoreinforesult = new TenantStoreInfoEntity
                    {
                        TenantId = tenantId,
                        Name = tenantregistryresult.TenantName,
                        Status = "InActive",
                        IsPasswordChanged = false,
                        Password = string.Empty,
                        Storecodes = generatedStores
                    };

                    _unitOfWork.DbContext.TenantStoreInfos.Add(tenantstoreinforesult);
            await _unitOfWork.SaveChangesAsync();

            // Ensure the TenantStoreInfos.Status column reflects the current activation state
            try
            {
                var tsi = await GetTenantStoreByTenantIdAsync(tenantId);
                if (tsi != null)
                {
                    // Determine whether any store for this tenant is marked active in TenantStoreStatuses
                    var anyActive = await _unitOfWork.DbContext.TenantStoreStatuses
                        .AnyAsync(s => s.TenantId == tenantId && s.IsActive);

                    tsi.Status = anyActive ? "Active" : "InActive";
                    // Save status change to TenantStoreInfos
                    await _unitOfWork.SaveChangesAsync();
                }
            }
            catch
            {
                // ignore failures updating mirror status to avoid breaking activation flow
            }
                }

                var storeInfoStatus = (tenantstoreinforesult?.Status ?? string.Empty).Trim();
                var storeInfoIsActive = string.Equals(storeInfoStatus, "Active", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(storeInfoStatus, "Approved", StringComparison.OrdinalIgnoreCase);

                if (!storeInfoIsActive)
                {
                    return ActionSet.ActionReturnType(HttpStatusCode.Forbidden, new IOResponse
                    {
                        StatusCode = "403",
                        Email = eMail,
                        Message = StorePendingActivationMessage,
                        Storecodes = new List<string>()
                    });
                }

                List<string> stores = tenantstoreinforesult.Storecodes ?? new List<string>();

                // Build per-store configuration summaries so dashboard consumers can display currency without extra requests.
                var storeConfigs = new List<StoreConfigurationDto>();
                foreach (var code in stores)
                {
                    var normalized = (code ?? string.Empty).Trim();
                    var cfgEntity = await _unitOfWork.DbContext.StoreConfigurations
                        .FirstOrDefaultAsync(x => x.TenantId == tenantregistryresult.TenantId && x.StoreCode == normalized);

                    string cfgJson = null;
                    string currencyCode = null;
                    string currencySymbol = null;
                    string currencyLocale = null;
                    int? currencyDigits = null;

                    if (cfgEntity != null)
                    {
                        cfgJson = BuildConfigurationJsonWithCurrencyOverrides(cfgEntity);
                        currencyCode = cfgEntity.CurrencyCode;
                        currencySymbol = cfgEntity.CurrencySymbol;
                        currencyLocale = cfgEntity.CurrencyLocale;
                        currencyDigits = cfgEntity.CurrencyDecimalDigits;
                    }
                    else
                    {
                        // Fall back to tenant-level configuration or tenant store info currency
                        var tenantLevelCfg = await _unitOfWork.DbContext.StoreConfigurations
                            .FirstOrDefaultAsync(x => x.TenantId == tenantregistryresult.TenantId && (x.StoreCode == null || x.StoreCode == string.Empty));

                        cfgJson = tenantLevelCfg != null ? BuildConfigurationJsonWithCurrencyOverrides(tenantLevelCfg) : string.Empty;

                        // Resolve currency precedence: TenantStoreInfos -> tenant-level cfg -> country defaults
                        var tsi = tenantstoreinforesult;
                        if (!string.IsNullOrWhiteSpace(tsi?.CurrencyCode)) currencyCode = tsi.CurrencyCode;
                        if (!string.IsNullOrWhiteSpace(tsi?.CurrencySymbol)) currencySymbol = tsi.CurrencySymbol;
                        if (!string.IsNullOrWhiteSpace(tsi?.CurrencyLocale)) currencyLocale = tsi.CurrencyLocale;
                        if (tsi?.CurrencyDecimalDigits.HasValue == true) currencyDigits = tsi.CurrencyDecimalDigits;

                        if (string.IsNullOrWhiteSpace(currencyCode) || string.IsNullOrWhiteSpace(currencySymbol) || string.IsNullOrWhiteSpace(currencyLocale) || currencyDigits == null)
                        {
                            if (tenantLevelCfg != null)
                            {
                                currencyCode = currencyCode ?? tenantLevelCfg.CurrencyCode;
                                currencySymbol = currencySymbol ?? tenantLevelCfg.CurrencySymbol;
                                currencyLocale = currencyLocale ?? tenantLevelCfg.CurrencyLocale;
                                currencyDigits = currencyDigits ?? tenantLevelCfg.CurrencyDecimalDigits;
                            }
                        }

                        if (string.IsNullOrWhiteSpace(currencyCode) || string.IsNullOrWhiteSpace(currencySymbol) || string.IsNullOrWhiteSpace(currencyLocale) || currencyDigits == null)
                        {
                            var defaultCfg = CountryCurrencyMapping.Resolve(tenantregistryresult.CountryCode, tenantregistryresult.Country);
                            if (defaultCfg != null)
                            {
                                currencyCode = currencyCode ?? defaultCfg.CurrencyCode;
                                currencySymbol = currencySymbol ?? defaultCfg.CurrencySymbol;
                                currencyLocale = currencyLocale ?? defaultCfg.CurrencyLocale;
                                currencyDigits = currencyDigits ?? defaultCfg.DecimalDigits;
                            }
                        }
                    }

                    storeConfigs.Add(new StoreConfigurationDto
                    {
                        StoreCode = normalized,
                        ConfigurationJson = cfgJson,
                        CurrencyCode = currencyCode,
                        CurrencySymbol = currencySymbol,
                        CurrencyLocale = currencyLocale,
                        CurrencyDecimalDigits = currencyDigits
                    });
                }

                // Also include per-store activation statuses so callers that request
                // full tenant store details receive authoritative IsActive flags
                // without needing a separate API call.
                var tenantStatuses = await _unitOfWork.DbContext.TenantStoreStatuses
                    .Where(x => x.TenantId == tenantregistryresult.TenantId)
                    .ToListAsync();

                var statusDtos = stores
                    .Select(code =>
                    {
                        var status = tenantStatuses.FirstOrDefault(s => string.Equals(s.StoreCode, code, StringComparison.OrdinalIgnoreCase));
                        // If no per-store status record exists, fall back to the tenant-level
                        // TenantStoreInfo.Status mirror which may be updated to "Active" when
                        // any store for the tenant is marked active.
                        var fallbackActive = string.Equals(tenantstoreinforesult?.Status, "Active", StringComparison.OrdinalIgnoreCase);
                        return new TenantStoreStatusDto
                        {
                            StoreCode = code,
                            IsActive = status?.IsActive ?? fallbackActive,
                            ActivatedBy = status?.ActivatedBy,
                            ActivatedDate = status?.ActivatedDate,
                            TenantId = tenantregistryresult?.TenantId,
                            TenantName = tenantregistryresult?.TenantName,
                            TenantEmail = tenantregistryresult?.Email
                        };
                    })
                    .ToList();

                return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse
                {
                    StatusCode = "200",
                    Email = eMail,
                    Storecodes = stores,
                    StoreConfigurations = storeConfigs,
                    StoreStatuses = statusDtos
                });
            }
            else
            {
                return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_EMAIL_MESSAGE, Storecodes = new List<string>() });
            }
        }

        public async Task<ActionReturnType> CheckIsPasswordChangedByTenant(string eMail)
        {
            if (!string.IsNullOrEmpty(eMail))
            {
                var tenantregistryresult = await GetTenantByEmailAsync(eMail);
                if (tenantregistryresult == null)
                    return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse { StatusCode = "404", Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_EMAIL_MESSAGE });
                string tenantId = tenantregistryresult.TenantId;
                var passchangeresult = await GetTenantStoreByTenantIdAsync(tenantId);
                if (passchangeresult != null)
                {
                    string status = Convert.ToString(passchangeresult.IsPasswordChanged);
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = eMail, Message = status });
                }
            }
            else
            {
                return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = eMail, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_EMAIL_MESSAGE });
            }
            return ActionSet.ActionReturnType(HttpStatusCode.InternalServerError, new IOResponse { StatusCode = "500", Email = "", Message = IdentityValidationMessage.IDENTITY_LOGINTENANT_ERROR_MESSAGE });
        }

        public async Task<ActionReturnType> ChangePasswordForTenant(string Email, string NewPassword, string OldPassword)
        {
            if (!string.IsNullOrEmpty(Email))
            {
                // Super admins are not tenants, so they are handled before the tenant lookup.
                var superAdminEmail = Email.Trim();
                var normalizedSuperAdminEmail = superAdminEmail.ToLower();
                var superAdmin = await _unitOfWork.DbContext.SuperAdmins
                    .FirstOrDefaultAsync(sa => sa.IsActive
                        && sa.Email != null
                        && sa.Email.ToLower() == normalizedSuperAdminEmail);

                if (superAdmin != null)
                {
                    superAdmin.IsPasswordChanged = true;
                    superAdmin.Password = PasswordHasher.Hash(NewPassword);
            await _unitOfWork.SaveChangesAsync();
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = Email, Message = IdentityValidationMessage.IDENTITY_DATAFOUNDCHANGEPASSWORDL_MESSAGE });
                }

                var tenantregistryresult = await GetTenantByEmailAsync(Email);
                if (tenantregistryresult == null)
                    return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse { StatusCode = "404", Email = Email, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_EMAIL_MESSAGE });
                string tenantId = tenantregistryresult.TenantId;
                var changepassresult = await GetTenantStoreByTenantIdAsync(tenantId);
                if (changepassresult != null)
                {
                    changepassresult.IsPasswordChanged = true;
                    changepassresult.Password = PasswordHasher.Hash(NewPassword);
                await _unitOfWork.SaveChangesAsync();
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = Email, Message = IdentityValidationMessage.IDENTITY_DATAFOUNDCHANGEPASSWORDL_MESSAGE });
                }
            }
            else
            {
                return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = Email, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_EMAIL_MESSAGE });
            }
            return ActionSet.ActionReturnType(HttpStatusCode.InternalServerError, new IOResponse { StatusCode = "500", Email = Email, Message = IdentityValidationMessage.IDENTITY_LOGINTENANT_ERROR_MESSAGE });
        }

        public async Task<ActionReturnType> ForgotPasswordForTenant(string Email)
        {
            if (!string.IsNullOrEmpty(Email))
            {
                // Super admins are not tenants, so they are handled before the tenant lookup.
                var superAdminEmail = Email.Trim();
                var normalizedSuperAdminEmail = superAdminEmail.ToLower();
                var superAdmin = await _unitOfWork.DbContext.SuperAdmins
                    .FirstOrDefaultAsync(sa => sa.IsActive
                        && sa.Email != null
                        && sa.Email.ToLower() == normalizedSuperAdminEmail);

                if (superAdmin != null)
                {
                    var superAdminPassword = Utility.encode(Email, 8);
                    superAdmin.IsPasswordChanged = false;
                    superAdmin.Password = PasswordHasher.Hash(superAdminPassword);
                await _unitOfWork.SaveChangesAsync();
                    await SendEmailToChangePasswordAsync(Email, superAdminPassword);
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { Email = Email, Message = IdentityValidationMessage.IDENTITY_DATAFOUND_CHANGEPASSWORDSUCCESS_MESSAGE });
                }

                var tenantfogotpasswordresult = await GetTenantByEmailAsync(Email);
                if (tenantfogotpasswordresult == null)
                    return ActionSet.ActionReturnType(HttpStatusCode.NotFound, new IOResponse { StatusCode = "404", Email = Email, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_EMAIL_MESSAGE });

                string tenantId = tenantfogotpasswordresult.TenantId;
                var forgotpassresult = await GetTenantStoreByTenantIdAsync(tenantId);
                if (forgotpassresult != null)
                {
                    string password = string.Empty;
                    password = Utility.encode(Email, 8);
                    forgotpassresult.IsPasswordChanged = false;
                    forgotpassresult.Password = PasswordHasher.Hash(password);
            await _unitOfWork.SaveChangesAsync();
                    await SendEmailToChangePasswordAsync(Email, password);
                    return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { Email = Email, Message = IdentityValidationMessage.IDENTITY_DATAFOUND_CHANGEPASSWORDSUCCESS_MESSAGE });
                }
            }
            else
            {
                return ActionSet.ActionReturnType(HttpStatusCode.OK, new IOResponse { StatusCode = "200", Email = Email, Message = IdentityValidationMessage.IDENTITY_DATANOTFOUND_EMAIL_MESSAGE });
            }
            return ActionSet.ActionReturnType(HttpStatusCode.InternalServerError, new IOResponse { StatusCode = "500", Email = Email, Message = IdentityValidationMessage.IDENTITY_LOGINTENANT_ERROR_MESSAGE });
        }

        private async Task<TenantEntity> GetTenantByEmailAsync(string email)
        {
            var normalizedEmail = (email ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(normalizedEmail))
            {
                return null;
            }

            var tenant = await _unitOfWork.DbContext.Tenants
                .Where(em => em.Email == normalizedEmail)
                .Select(em => new TenantEntity
                {
                    Id = em.Id,
                    NoOfStores = em.NoOfStores,
                    TenantId = em.TenantId,
                    TenantName = em.TenantName,
                    Email = em.Email,
                    PhoneNumber = em.PhoneNumber,
                    Country = em.Country,
                    CountryCode = em.CountryCode,
                    TimeZoneIana = em.TimeZoneIana,
                    PhoneDialingCode = em.PhoneDialingCode,
                    CreatedDate = em.CreatedDate,
                    ModifiedDate = em.ModifiedDate,
                    PlanCode = em.PlanCode,
                    SubscriptionStatus = em.SubscriptionStatus,
                    TrialStartUtc = em.TrialStartUtc,
                    TrialEndUtc = em.TrialEndUtc,
                    ApprovalStatus = em.ApprovalStatus,
                    ApprovalReason = em.ApprovalReason,
                    ApprovedBy = em.ApprovedBy,
                    ApprovalDate = em.ApprovalDate
                })
                .FirstOrDefaultAsync();
            if (tenant != null)
            {
                return tenant;
            }

            var normalizedEmailLower = normalizedEmail.ToLower();
            return await _unitOfWork.DbContext.Tenants
                .Where(em => em.Email != null && em.Email.Trim().ToLower() == normalizedEmailLower)
                .Select(em => new TenantEntity
                {
                    Id = em.Id,
                    NoOfStores = em.NoOfStores,
                    TenantId = em.TenantId,
                    TenantName = em.TenantName,
                    Email = em.Email,
                    PhoneNumber = em.PhoneNumber,
                    Country = em.Country,
                    CountryCode = em.CountryCode,
                    TimeZoneIana = em.TimeZoneIana,
                    PhoneDialingCode = em.PhoneDialingCode,
                    CreatedDate = em.CreatedDate,
                    ModifiedDate = em.ModifiedDate,
                    PlanCode = em.PlanCode,
                    SubscriptionStatus = em.SubscriptionStatus,
                    TrialStartUtc = em.TrialStartUtc,
                    TrialEndUtc = em.TrialEndUtc,
                    ApprovalStatus = em.ApprovalStatus,
                    ApprovalReason = em.ApprovalReason,
                    ApprovedBy = em.ApprovedBy,
                    ApprovalDate = em.ApprovalDate
                })
                .FirstOrDefaultAsync();
        }

        private Task<TenantStoreInfoEntity> GetTenantStoreByTenantIdAsync(string tenantId)
            => _unitOfWork.DbContext.TenantStoreInfos.FirstOrDefaultAsync(tsi => tsi.TenantId == tenantId);

    }
}
