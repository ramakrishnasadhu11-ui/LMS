using AutoMapper;
using LMS.Master.BusinessSerive.Data;
using LMS.Master.BusinessSerive.Services;
using LMS.Master.DTO;
using LMS.Master.DTO.Entity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class RazorpayWebhookSecretLifecycleIntegrationTests : IClassFixture<RazorpaySqlServerFixture>
    {
        private readonly RazorpaySqlServerFixture _fixture;

        public RazorpayWebhookSecretLifecycleIntegrationTests(RazorpaySqlServerFixture fixture)
        {
            _fixture = fixture;
        }

        [Fact]
        public async Task MasterEmailSender_ResolvesMixedCaseSmtpIntegration()
        {
            EnsureFixtureReady();
            const string tenant = "tenant-email-translation";
            const string store = "store-email-translation";
            await using var db = _fixture.CreateDbContext();
            db.TenantIntegrationSettings.Add(new TenantIntegrationSettingsEntity
            {
                TenantName = tenant,
                StoreCode = store,
                Category = "eMaIl",
                ProviderKey = "SmTp",
                ProviderDisplayName = "SMTP",
                EncryptedSettingsJson = "{\"Public\":{\"Host\":\"tenant.smtp.test\",\"Port\":\"2525\",\"From\":\"tenant@example.test\",\"EnableSsl\":\"false\"},\"Secret\":{\"Username\":\"tenant-user\",\"Password\":\"tenant-password\"}}",
                CreatedDate = DateTime.UtcNow,
                ModifiedDate = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            var configuration = new ConfigurationBuilder().Build();
            var sender = new MasterEmailSender(db, configuration, NullLogger<MasterEmailSender>.Instance);

            var settings = await sender.ResolveSettingsAsync(tenant, store);

            Assert.Equal("tenant.smtp.test", settings.Host);
            Assert.Equal(2525, settings.Port);
            Assert.Equal("tenant-user", settings.Username);
            Assert.Equal("tenant-password", settings.Password);
            Assert.Equal("tenant@example.test", settings.SenderEmail);
            Assert.False(settings.EnableSsl);
        }

        [Fact]
        public async Task Save_WithoutWebhookSecret_GeneratesSecret()
        {
            EnsureFixtureReady();
            var (tenant, store) = NewScope();

            await using var context = _fixture.CreateDbContext();
            var service = _fixture.CreateService(context);

            var saveResult = await service.SaveTenantIntegrationSettings(BuildRazorpayDto(tenant, store));
            Assert.Equal(HttpStatusCode.OK, saveResult.StatusCode);

            var record = await context.TenantIntegrationSettings
                .AsNoTracking()
                .SingleAsync(x => x.TenantName == tenant && x.StoreCode == store && x.Category == IntegrationConstants.Category.Payments && x.ProviderKey == "razorpay");

            var payload = ParsePayload(record.EncryptedSettingsJson, _fixture.EncryptionKey);
            var webhookSecret = GetSecret(payload, "WebhookSecret");

            Assert.False(string.IsNullOrWhiteSpace(webhookSecret));
            Assert.Equal("true", GetSecret(payload, "__els_webhook_secret_managed"), ignoreCase: true);
            Assert.Equal("false", GetSecret(payload, "__els_webhook_secret_revealed"), ignoreCase: true);
        }

        [Fact]
        public async Task Save_UnrelatedUpdate_PreservesExistingWebhookSecret()
        {
            EnsureFixtureReady();
            var (tenant, store) = NewScope();

            await using var context = _fixture.CreateDbContext();
            var service = _fixture.CreateService(context);

            await service.SaveTenantIntegrationSettings(BuildRazorpayDto(tenant, store));
            var initialRecord = await context.TenantIntegrationSettings
                .AsNoTracking()
                .SingleAsync(x => x.TenantName == tenant && x.StoreCode == store && x.Category == IntegrationConstants.Category.Payments && x.ProviderKey == "razorpay");
            var initialSecret = GetSecret(ParsePayload(initialRecord.EncryptedSettingsJson, _fixture.EncryptionKey), "WebhookSecret");

            var updateDto = BuildRazorpayDto(tenant, store);
            updateDto.PublicSettings["DisplayName"] = "Updated name";
            var updateResult = await service.SaveTenantIntegrationSettings(updateDto);
            Assert.Equal(HttpStatusCode.OK, updateResult.StatusCode);

            var updatedRecord = await context.TenantIntegrationSettings
                .AsNoTracking()
                .SingleAsync(x => x.TenantName == tenant && x.StoreCode == store && x.Category == IntegrationConstants.Category.Payments && x.ProviderKey == "razorpay");
            var updatedSecret = GetSecret(ParsePayload(updatedRecord.EncryptedSettingsJson, _fixture.EncryptionKey), "WebhookSecret");

            Assert.Equal(initialSecret, updatedSecret);
        }

        [Fact]
        public async Task ManualWebhookSecret_CannotBeRevealed()
        {
            EnsureFixtureReady();
            var (tenant, store) = NewScope();

            await using var context = _fixture.CreateDbContext();
            var service = _fixture.CreateService(context);

            var dto = BuildRazorpayDto(tenant, store);
            dto.SecretSettings["WebhookSecret"] = "manual-webhook-secret-value";
            var saveResult = await service.SaveTenantIntegrationSettings(dto);
            Assert.Equal(HttpStatusCode.OK, saveResult.StatusCode);

            var revealResult = await service.RevealTenantIntegrationWebhookSecretOnce(tenant, store, IntegrationConstants.Category.Payments, "razorpay");
            Assert.Equal(HttpStatusCode.BadRequest, revealResult.StatusCode);

            var response = Assert.IsType<CustomerIOResponse>(revealResult.ResultSet);
            Assert.Contains("not generated by ELS", response.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task ElsGeneratedSecret_CanBeRevealedExactlyOnce_AndSecondRevealRejected()
        {
            EnsureFixtureReady();
            var (tenant, store) = NewScope();

            await using var context = _fixture.CreateDbContext();
            var service = _fixture.CreateService(context);

            await service.SaveTenantIntegrationSettings(BuildRazorpayDto(tenant, store));

            var firstReveal = await service.RevealTenantIntegrationWebhookSecretOnce(tenant, store, IntegrationConstants.Category.Payments, "razorpay");
            Assert.Equal(HttpStatusCode.OK, firstReveal.StatusCode);
            var firstPayload = Assert.IsType<TenantIntegrationRevealWebhookSecretResponseDto>(firstReveal.ResultSet);
            Assert.False(string.IsNullOrWhiteSpace(firstPayload.WebhookSecret));

            var secondReveal = await service.RevealTenantIntegrationWebhookSecretOnce(tenant, store, IntegrationConstants.Category.Payments, "razorpay");
            Assert.Equal(HttpStatusCode.Conflict, secondReveal.StatusCode);
        }

        [Fact]
        public async Task Rotation_GeneratesDifferentSecret_AndDisablesIntegration()
        {
            EnsureFixtureReady();
            var (tenant, store) = NewScope();

            await using var context = _fixture.CreateDbContext();
            var service = _fixture.CreateService(context);

            await service.SaveTenantIntegrationSettings(BuildRazorpayDto(tenant, store));
            var firstReveal = await service.RevealTenantIntegrationWebhookSecretOnce(tenant, store, IntegrationConstants.Category.Payments, "razorpay");
            var oldSecret = Assert.IsType<TenantIntegrationRevealWebhookSecretResponseDto>(firstReveal.ResultSet).WebhookSecret;

            var record = await context.TenantIntegrationSettings.SingleAsync(x => x.TenantName == tenant && x.StoreCode == store && x.Category == IntegrationConstants.Category.Payments && x.ProviderKey == "razorpay");
            record.IsEnabled = true;
            await context.SaveChangesAsync();

            var rotateResult = await service.RotateTenantIntegrationWebhookSecret(tenant, store, IntegrationConstants.Category.Payments, "razorpay");
            Assert.Equal(HttpStatusCode.OK, rotateResult.StatusCode);

            var rotatedRecord = await context.TenantIntegrationSettings
                .AsNoTracking()
                .SingleAsync(x => x.TenantName == tenant && x.StoreCode == store && x.Category == IntegrationConstants.Category.Payments && x.ProviderKey == "razorpay");
            Assert.False(rotatedRecord.IsEnabled);

            var postRotateReveal = await service.RevealTenantIntegrationWebhookSecretOnce(tenant, store, IntegrationConstants.Category.Payments, "razorpay");
            Assert.Equal(HttpStatusCode.OK, postRotateReveal.StatusCode);
            var newSecret = Assert.IsType<TenantIntegrationRevealWebhookSecretResponseDto>(postRotateReveal.ResultSet).WebhookSecret;

            Assert.NotEqual(oldSecret, newSecret);
        }

        [Fact]
        public async Task ConcurrentReveal_OnlyOneSucceeds()
        {
            EnsureFixtureReady();
            var (tenant, store) = NewScope();

            await using (var setupContext = _fixture.CreateDbContext())
            {
                var setupService = _fixture.CreateService(setupContext);
                await setupService.SaveTenantIntegrationSettings(BuildRazorpayDto(tenant, store));
            }

            var gate = new ManualResetEventSlim(false);

            async Task<HttpStatusCode> RunRevealAsync()
            {
                await using var context = _fixture.CreateDbContext();
                var service = _fixture.CreateService(context);
                gate.Wait();
                var result = await service.RevealTenantIntegrationWebhookSecretOnce(tenant, store, IntegrationConstants.Category.Payments, "razorpay");
                return result.StatusCode;
            }

            var t1 = Task.Run(RunRevealAsync);
            var t2 = Task.Run(RunRevealAsync);
            gate.Set();

            var statuses = await Task.WhenAll(t1, t2);
            Assert.Equal(1, statuses.Count(x => x == HttpStatusCode.OK));
            Assert.Equal(1, statuses.Count(x => x == HttpStatusCode.Conflict));
            Assert.Equal(2, statuses.Length);
        }

        [Fact]
        public async Task ResolveRazorpayCredentials_TestMode_FallsBackToUsernamePassword()
        {
            EnsureFixtureReady();
            var (tenant, store) = NewScope();

            await using var context = _fixture.CreateDbContext();
            var service = _fixture.CreateService(context);

            var dto = BuildRazorpayDto(tenant, store);
            dto.SecretSettings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Username"] = "test-mode-username",
                ["Password"] = "test-mode-password"
            };

            var saveResult = await service.SaveTenantIntegrationSettings(dto);
            Assert.Equal(HttpStatusCode.OK, saveResult.StatusCode);

            await EnableRazorpayIntegrationAsync(context, tenant, store);

            var resolved = await ResolveRazorpayCredentialsForTestAsync(service, tenant, store);
            Assert.True(resolved.Success);
            Assert.True(resolved.IsTestMode);
            Assert.Equal("test-mode-username", resolved.KeyId);
            Assert.Equal("test-mode-password", resolved.KeySecret);
        }

        [Fact]
        public async Task ResolveRazorpayCredentials_TestMode_PrefersTestKeysOverUsernamePassword()
        {
            EnsureFixtureReady();
            var (tenant, store) = NewScope();

            await using var context = _fixture.CreateDbContext();
            var service = _fixture.CreateService(context);

            var dto = BuildRazorpayDto(tenant, store);
            dto.SecretSettings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["TestKeyId"] = "preferred-test-key-id",
                ["TestKeySecret"] = "preferred-test-key-secret",
                ["Username"] = "fallback-username",
                ["Password"] = "fallback-password"
            };

            var saveResult = await service.SaveTenantIntegrationSettings(dto);
            Assert.Equal(HttpStatusCode.OK, saveResult.StatusCode);

            await EnableRazorpayIntegrationAsync(context, tenant, store);

            var resolved = await ResolveRazorpayCredentialsForTestAsync(service, tenant, store);
            Assert.True(resolved.Success);
            Assert.True(resolved.IsTestMode);
            Assert.Equal("preferred-test-key-id", resolved.KeyId);
            Assert.Equal("preferred-test-key-secret", resolved.KeySecret);
        }

        private static TenantIntegrationSettingsDto BuildRazorpayDto(string tenant, string store)
        {
            return new TenantIntegrationSettingsDto
            {
                TenantName = tenant,
                StoreCode = store,
                Category = IntegrationConstants.Category.Payments,
                ProviderKey = "razorpay",
                ProviderDisplayName = "Razorpay",
                IsTestMode = true,
                PublicSettings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Provider"] = "Razorpay"
                },
                SecretSettings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["TestKeyId"] = "rzp_test_key_id",
                    ["TestKeySecret"] = "rzp_test_key_secret"
                }
            };
        }

        private void EnsureFixtureReady()
        {
            Assert.True(_fixture.IsAvailable, _fixture.UnavailableReason ?? "SQL Server test fixture unavailable.");
        }

        private static (string Tenant, string Store) NewScope()
            => ($"tenant-{Guid.NewGuid():N}", $"store-{Guid.NewGuid():N}");

        private static async Task EnableRazorpayIntegrationAsync(MasterDbContext context, string tenant, string store)
        {
            var record = await context.TenantIntegrationSettings
                .SingleAsync(x => x.TenantName == tenant
                                  && x.StoreCode == store
                                  && x.Category == IntegrationConstants.Category.Payments
                                  && x.ProviderKey == "razorpay");

            record.IsEnabled = true;
            await context.SaveChangesAsync();
        }

        private static async Task<(bool Success, string KeyId, string KeySecret, bool IsTestMode, string ErrorMessage)> ResolveRazorpayCredentialsForTestAsync(Customerservice service, string tenant, string store)
        {
            var method = typeof(Customerservice).GetMethod("ResolveRazorpayCredentialsAsync", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);

            var task = (Task<(bool Success, string KeyId, string KeySecret, bool IsTestMode, string ErrorMessage)>)method.Invoke(service, new object[] { tenant, store });
            return await task;
        }

        private static JsonElement ParsePayload(string encryptedPayload, string keyMaterial)
        {
            var decrypted = DecryptString(encryptedPayload, keyMaterial);
            using var document = JsonDocument.Parse(decrypted);
            return document.RootElement.Clone();
        }

        private static string GetSecret(JsonElement payload, string key)
        {
            if (!payload.TryGetProperty("Secret", out var secret) || secret.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var property in secret.EnumerateObject())
            {
                if (string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value.GetString();
                }
            }

            return null;
        }

        private static string DecryptString(string encryptedText, string keyMaterial)
        {
            if (string.IsNullOrWhiteSpace(encryptedText) || !encryptedText.Contains(':'))
            {
                return string.Empty;
            }

            var parts = encryptedText.Split(':');
            var iv = Convert.FromBase64String(parts[0]);
            var cipherBytes = Convert.FromBase64String(parts[1]);

            using var sha256 = SHA256.Create();
            var key = sha256.ComputeHash(Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(keyMaterial)
                ? "LMS_Master_Default_Integration_Key"
                : keyMaterial));

            using var aes = Aes.Create();
            aes.Key = key;
            aes.IV = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            var decryptor = aes.CreateDecryptor(aes.Key, aes.IV);
            var plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
            return Encoding.UTF8.GetString(plainBytes);
        }
    }

    public sealed class RazorpaySqlServerFixture : IAsyncLifetime
    {
        private readonly string _databaseName = $"LmsMasterWebhookTests_{Guid.NewGuid():N}";
        private DbContextOptions<MasterDbContext> _dbOptions;

        public bool IsAvailable { get; private set; }
        public string UnavailableReason { get; private set; }
        public string EncryptionKey { get; } = "LMS_Master_Test_Integration_Key";

        public string ConnectionString =>
            $"Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;Initial Catalog={_databaseName};TrustServerCertificate=True;MultipleActiveResultSets=True";

        public Task InitializeAsync()
        {
            try
            {
                _dbOptions = new DbContextOptionsBuilder<MasterDbContext>()
                    .UseSqlServer(ConnectionString)
                    .Options;

                using var db = new MasterDbContext(_dbOptions);
                db.Database.EnsureCreated();
                IsAvailable = true;
            }
            catch (Exception ex)
            {
                IsAvailable = false;
                UnavailableReason = $"SQL Server LocalDB unavailable for integration tests: {ex.GetType().Name}";
            }

            return Task.CompletedTask;
        }

        public Task DisposeAsync()
        {
            if (!IsAvailable)
            {
                return Task.CompletedTask;
            }

            try
            {
                using var db = new MasterDbContext(_dbOptions);
                db.Database.EnsureDeleted();
            }
            catch
            {
            }

            return Task.CompletedTask;
        }

        public MasterDbContext CreateDbContext()
        {
            return new MasterDbContext(_dbOptions);
        }

        public MasterDbContext CreateDbContext(params IInterceptor[] interceptors)
        {
            if (interceptors == null || interceptors.Length == 0)
            {
                return new MasterDbContext(_dbOptions);
            }

            var builder = new DbContextOptionsBuilder<MasterDbContext>()
                .UseSqlServer(ConnectionString)
                .AddInterceptors(interceptors);

            return new MasterDbContext(builder.Options);
        }

        public Customerservice CreateService(MasterDbContext context, string tenant = null, string store = null)
        {
            var mapperConfig = new MapperConfiguration(cfg =>
            {
                cfg.CreateMap<TenantIntegrationSettingsEntity, TenantIntegrationSettingsDto>();
                cfg.CreateMap<TaxInvoiceSettingsEntity, TaxInvoiceSettingsDto>();
                cfg.CreateMap<TaxInvoiceSettingsDto, TaxInvoiceSettingsEntity>()
                    .ForMember(dest => dest.Id, opt => opt.Ignore())
                    .ForMember(dest => dest.CreatedDate, opt => opt.Ignore())
                    .ForMember(dest => dest.ModifiedDate, opt => opt.Ignore())
                    .ForMember(dest => dest.RowVersion, opt => opt.Ignore())
                    .ForMember(dest => dest.Components, opt => opt.Ignore());
            });

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["IntegrationSettings:EncryptionKey"] = EncryptionKey,
                    ["IntegrationSettings:MasterApiPublicBaseUrl"] = "https://master-api.test.local"
                })
                .Build();

            var hostEnvironment = new TestWebHostEnvironment
            {
                ContentRootPath = AppContext.BaseDirectory
            };

            var httpContext = new DefaultHttpContext();
            if (!string.IsNullOrWhiteSpace(tenant) && !string.IsNullOrWhiteSpace(store))
            {
                httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim("tenantName", tenant),
                    new Claim("storeCodes", store),
                    new Claim("storeCode", store)
                }, "Test"));
            }

            return new Customerservice(
                mapperConfig.CreateMapper(),
                context,
                configuration,
                NullLogger<Customerservice>.Instance,
                hostEnvironment,
                new NotificationOutboxService(context),
                new HttpContextAccessor { HttpContext = httpContext });
        }

        private sealed class TestWebHostEnvironment : IWebHostEnvironment
        {
            public string ApplicationName { get; set; }
            public IFileProvider WebRootFileProvider { get; set; }
            public string WebRootPath { get; set; }
            public string EnvironmentName { get; set; }
            public string ContentRootPath { get; set; }
            public IFileProvider ContentRootFileProvider { get; set; }
        }
    }
}
