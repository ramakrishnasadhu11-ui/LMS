using LMS.Master.BusinessSerive.Interfaces;
using Microsoft.Extensions.Configuration;
using System;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.IdentityModel.Tokens;

namespace LMS.Master.BusinessSerive.Services
{
    public sealed class IdentityStoreConfigurationProvider : IStoreConfigurationProvider
    {
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;

        public IdentityStoreConfigurationProvider(HttpClient httpClient, IConfiguration configuration)
        {
            _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            _configuration = configuration;
        }

        public async Task<string> GetConfigurationJsonAsync(string tenantName, string storeCode, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(tenantName)) throw new ArgumentException("Tenant is required.", nameof(tenantName));
            if (string.IsNullOrWhiteSpace(storeCode)) throw new ArgumentException("Store is required.", nameof(storeCode));

            var path = $"Login/GetStoreConfiguration?tenantEmail={Uri.EscapeDataString(tenantName.Trim())}&storeCode={Uri.EscapeDataString(storeCode.Trim())}";
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateServiceToken());
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException("Store configuration could not be retrieved.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (!TryGetConfigurationJson(document.RootElement, out var configurationJson))
            {
                throw new InvalidOperationException("Store configuration response is invalid.");
            }

            return configurationJson;
        }

        private static bool TryGetConfigurationJson(JsonElement root, out string configurationJson)
        {
            configurationJson = null;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, "ConfigurationJson", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.String)
                {
                    configurationJson = property.Value.GetString();
                    return !string.IsNullOrWhiteSpace(configurationJson);
                }
            }

            return false;
        }

        private string CreateServiceToken()
        {
            var issuer = GetJwtValue("Issuer");
            var audience = GetJwtValue("Audience");
            var signingKey = GetJwtValue("SigningKey");
            if (string.IsNullOrWhiteSpace(issuer)
                || string.IsNullOrWhiteSpace(audience)
                || string.IsNullOrWhiteSpace(signingKey))
            {
                throw new InvalidOperationException("Identity API service authentication is not configured.");
            }

            var now = DateTime.UtcNow;
            var token = new JwtSecurityToken(
                issuer: issuer.Trim(),
                audience: audience.Trim(),
                claims: new[]
                {
                    new Claim(JwtRegisteredClaimNames.Sub, "lms-master-api"),
                    new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
                },
                notBefore: now.AddSeconds(-5),
                expires: now.AddMinutes(5),
                signingCredentials: new SigningCredentials(
                    new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                    SecurityAlgorithms.HmacSha256));

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        private string GetJwtValue(string name)
            => Environment.GetEnvironmentVariable($"Jwt__{name}") ?? _configuration?[$"Jwt:{name}"];
    }
}
