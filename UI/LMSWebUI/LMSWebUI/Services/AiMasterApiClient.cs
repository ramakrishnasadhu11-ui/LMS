using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LMSWebUI.Services
{
    public sealed class AiMasterApiClient : IAiMasterApiClient
    {
        private const string AccessTokenSessionKey = "AccessToken";
        private const string AccessTokenExpiresAtUtcSessionKey = "AccessTokenExpiresAtUtc";
        private const string TenantNameSessionKey = "TenantName";
        private const string TenantStoreSessionKey = "TenantStore";
        private const string ReLoginMessage = "Session expired. Please log in again.";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly ILogger<AiMasterApiClient> _logger;
        private readonly Uri _masterApiBaseAddress;

        public AiMasterApiClient(
            IHttpClientFactory httpClientFactory,
            IOptions<ServiceEndpointsOptions> options,
            IHttpContextAccessor httpContextAccessor,
            ILogger<AiMasterApiClient> logger)
        {
            _httpClientFactory = httpClientFactory;
            _httpContextAccessor = httpContextAccessor;
            _logger = logger;

            var masterBaseUrl = options?.Value?.Master?.BaseUrl?.Trim();
            if (!Uri.TryCreate(masterBaseUrl, UriKind.Absolute, out var baseAddress))
            {
                throw new InvalidOperationException("Services:Master:BaseUrl is not configured correctly.");
            }

            _masterApiBaseAddress = new Uri(baseAddress.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
        }

        public async Task<AiMasterApiResponse<TResponse>> UploadDocumentAsync<TResponse>(
            IFormFile file,
            CancellationToken cancellationToken = default)
        {
            if (file == null)
            {
                throw new ArgumentNullException(nameof(file));
            }

            var client = CreateClient();
            const string relativeUrl = "api/ai/documents";
            using var request = new HttpRequestMessage(HttpMethod.Post, relativeUrl);
            ApplyAuthorization(request);

            var downstreamUrl = new Uri(client.BaseAddress!, relativeUrl);
            _logger.LogWarning(
                "Forwarding AI upload request to Master API. DownstreamUrl={DownstreamUrl}; FileName={FileName}; FileLength={FileLength}; FileContentType={FileContentType}",
                downstreamUrl,
                file.FileName,
                file.Length,
                file.ContentType);

            await using var fileStream = file.OpenReadStream();
            using var streamContent = new StreamContent(fileStream);
            if (!string.IsNullOrWhiteSpace(file.ContentType))
            {
                streamContent.Headers.ContentType = new MediaTypeHeaderValue(file.ContentType);
            }

            using var formData = new MultipartFormDataContent();
            formData.Add(streamContent, "file", file.FileName);
            request.Content = formData;

            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var contentType = response.Content.Headers.ContentType?.MediaType;
            var truncatedBody = TruncateForLog(responseBody, 1000);

            _logger.LogWarning(
                "Master API AI upload response received. ResponseFromMasterApi={ResponseFromMasterApi}; DownstreamUrl={DownstreamUrl}; StatusCode={StatusCode}; ContentType={ContentType}; BodyPreview={BodyPreview}",
                true,
                downstreamUrl,
                (int)response.StatusCode,
                contentType,
                truncatedBody);

            var payload = DeserializeResponse<TResponse>(responseBody);
            return new AiMasterApiResponse<TResponse>(
                (int)response.StatusCode,
                contentType,
                payload,
                responseBody);
        }

        public async Task<AiMasterApiResponse<TResponse>> ListDocumentsAsync<TResponse>(
            int page,
            int pageSize,
            string search,
            CancellationToken cancellationToken = default)
        {
            var client = CreateClient();
            var query = new StringBuilder("api/ai/documents?");
            query.Append("page=").Append(Uri.EscapeDataString(page.ToString(CultureInfo.InvariantCulture)));
            query.Append("&pageSize=").Append(Uri.EscapeDataString(pageSize.ToString(CultureInfo.InvariantCulture)));
            if (!string.IsNullOrWhiteSpace(search))
            {
                query.Append("&search=").Append(Uri.EscapeDataString(search.Trim()));
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, query.ToString());
            ApplyAuthorization(request);
            ApplyMcpTenantStoreScopeHeaders(request);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var typedPayload = DeserializeResponse<TResponse>(responseBody);
            return new AiMasterApiResponse<TResponse>(
                (int)response.StatusCode,
                response.Content.Headers.ContentType?.MediaType,
                typedPayload,
                responseBody);
        }

        public async Task<AiMasterApiResponse<TResponse>> AskAsync<TResponse>(
            object request,
            CancellationToken cancellationToken = default)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            var client = CreateClient();
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "api/ai/ask");
            ApplyAuthorization(httpRequest);
            ApplyMcpTenantStoreScopeHeaders(httpRequest);
            httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            httpRequest.Content = JsonContent.Create(request);

            using var response = await client.SendAsync(
                httpRequest,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var typedPayload = DeserializeResponse<TResponse>(responseBody);
            return new AiMasterApiResponse<TResponse>(
                (int)response.StatusCode,
                response.Content.Headers.ContentType?.MediaType,
                typedPayload,
                responseBody);
        }

        public async Task<AiMasterApiResponse<TResponse>> SendMcpAsync<TResponse>(
            object request,
            CancellationToken cancellationToken = default)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            var client = CreateClient();
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, "mcp");
            ApplyAuthorization(httpRequest);
            ApplyMcpTenantStoreScopeHeaders(httpRequest);
            httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            httpRequest.Content = JsonContent.Create(request);

            using var response = await client.SendAsync(
                httpRequest,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var typedPayload = DeserializeResponse<TResponse>(responseBody);
            return new AiMasterApiResponse<TResponse>(
                (int)response.StatusCode,
                response.Content.Headers.ContentType?.MediaType,
                typedPayload,
                responseBody);
        }

        private async Task<AiMasterApiResponse<TResponse>> SendJsonAsync<TResponse>(
            string relativeUrl,
            object payload,
            CancellationToken cancellationToken)
        {
            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }

            var client = CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, relativeUrl);
            ApplyAuthorization(request);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Content = JsonContent.Create(payload);

            using var response = await client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var typedPayload = DeserializeResponse<TResponse>(responseBody);
            return new AiMasterApiResponse<TResponse>(
                (int)response.StatusCode,
                response.Content.Headers.ContentType?.MediaType,
                typedPayload,
                responseBody);
        }

        private HttpClient CreateClient()
        {
            var client = _httpClientFactory.CreateClient();
            client.BaseAddress = _masterApiBaseAddress;
            return client;
        }

        private void ApplyAuthorization(HttpRequestMessage request)
        {
            if (!TryGetValidAccessToken(out var accessToken, out var validationError))
            {
                throw new UnauthorizedAccessException(validationError);
            }

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        private void ApplyMcpTenantStoreScopeHeaders(HttpRequestMessage request)
        {
            var httpContext = _httpContextAccessor?.HttpContext;
            if (httpContext?.Session == null)
            {
                throw new UnauthorizedAccessException("Session scope is unavailable. Please log in again.");
            }

            var tenantName = httpContext.Session.GetString(TenantNameSessionKey)?.Trim();
            var storeCode = httpContext.Session.GetString(TenantStoreSessionKey)?.Trim();

            if (string.IsNullOrWhiteSpace(tenantName) || string.IsNullOrWhiteSpace(storeCode))
            {
                throw new UnauthorizedAccessException("Selected tenant/store is missing from session. Please select a store and log in again.");
            }

            request.Headers.Remove("X-TenantName");
            request.Headers.Remove("X-StoreCode");
            request.Headers.TryAddWithoutValidation("X-TenantName", tenantName);
            request.Headers.TryAddWithoutValidation("X-StoreCode", storeCode);
        }

        private bool TryGetValidAccessToken(out string accessToken, out string validationError)
        {
            accessToken = string.Empty;
            validationError = ReLoginMessage;

            var httpContext = _httpContextAccessor?.HttpContext;
            if (httpContext == null)
            {
                return false;
            }

            var sessionToken = httpContext.Session?.GetString(AccessTokenSessionKey);
            if (!string.IsNullOrWhiteSpace(sessionToken))
            {
                accessToken = sessionToken.Trim();
            }
            else
            {
                return false;
            }

            var expiresAtRaw = httpContext.Session?.GetString(AccessTokenExpiresAtUtcSessionKey);
            var expiresAtUtc = DateTime.MinValue;
            var hasValidExpiry = !string.IsNullOrWhiteSpace(expiresAtRaw)
                && DateTime.TryParse(
                    expiresAtRaw,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out expiresAtUtc);

            if (!hasValidExpiry)
            {
                hasValidExpiry = TryGetTokenExpiryFromJwt(accessToken, out expiresAtUtc);
                if (hasValidExpiry)
                {
                    httpContext.Session?.SetString(AccessTokenExpiresAtUtcSessionKey, expiresAtUtc.ToUniversalTime().ToString("O"));
                }
            }

            if (!hasValidExpiry || expiresAtUtc.ToUniversalTime() <= DateTime.UtcNow)
            {
                httpContext.Session?.Remove(AccessTokenSessionKey);
                httpContext.Session?.Remove(AccessTokenExpiresAtUtcSessionKey);
                accessToken = string.Empty;
                return false;
            }

            validationError = string.Empty;
            return true;
        }

        private static bool TryGetTokenExpiryFromJwt(string accessToken, out DateTime expiresAtUtc)
        {
            expiresAtUtc = default;
            if (string.IsNullOrWhiteSpace(accessToken))
            {
                return false;
            }

            var tokenParts = accessToken.Split('.');
            if (tokenParts.Length < 2)
            {
                return false;
            }

            try
            {
                var payloadBytes = DecodeBase64Url(tokenParts[1]);
                using var document = JsonDocument.Parse(payloadBytes);
                if (!document.RootElement.TryGetProperty("exp", out var expElement))
                {
                    return false;
                }

                long expUnix;
                if (expElement.ValueKind == JsonValueKind.Number && expElement.TryGetInt64(out expUnix))
                {
                    expiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime;
                    return true;
                }

                if (expElement.ValueKind == JsonValueKind.String
                    && long.TryParse(expElement.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out expUnix))
                {
                    expiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime;
                    return true;
                }
            }
            catch
            {
            }

            return false;
        }

        private static byte[] DecodeBase64Url(string value)
        {
            var base64 = value.Replace('-', '+').Replace('_', '/');
            switch (base64.Length % 4)
            {
                case 2:
                    base64 += "==";
                    break;
                case 3:
                    base64 += "=";
                    break;
            }

            return Convert.FromBase64String(base64);
        }

        private static TResponse DeserializeResponse<TResponse>(string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
            {
                return default;
            }

            try
            {
                return JsonSerializer.Deserialize<TResponse>(responseBody, JsonOptions);
            }
            catch
            {
                return default;
            }
        }

        private static string TruncateForLog(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
            {
                return value;
            }

            return value.Substring(0, maxLength) + "...";
        }
    }
}