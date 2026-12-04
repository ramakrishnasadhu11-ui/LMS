using LMS.Master.BusinessSerive.Interfaces;
using Microsoft.Extensions.Configuration;
using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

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
            using var response = await _httpClient.GetAsync(path, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException("Store configuration could not be retrieved.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (!document.RootElement.TryGetProperty("ConfigurationJson", out var configurationJson))
            {
                throw new InvalidOperationException("Store configuration response is invalid.");
            }

            return configurationJson.GetString();
        }
    }
}
