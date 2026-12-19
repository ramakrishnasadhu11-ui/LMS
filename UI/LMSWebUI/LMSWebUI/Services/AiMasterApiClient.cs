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

        public async Task<AiMasterApiResponse<TResponse>> AskAsync<TResponse>(
            object request,
            CancellationToken cancellationToken = default)
        {
            return await SendJsonAsync<TResponse>("api/ai/ask", request, cancellationToken);
        }

        public async Task<AiMasterApiResponse<TResponse>> SendMcpAsync<TResponse>(
            object request,
            CancellationToken cancellationToken = default)
        {
            return await SendJsonAsync<TResponse>("mcp", request, cancellationToken);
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

            if (!TryDecodeJwtPayload(tokenParts[1], out var payloadJson))
            {
                return false;
            }

            try
            {
                using var payload = JsonDocument.Parse(payloadJson);
                if (!payload.RootElement.TryGetProperty("exp", out var expElement))
                {
                    return false;
                }

                long expUnixSeconds;
                if (expElement.ValueKind == JsonValueKind.Number)
                {
                    if (!expElement.TryGetInt64(out expUnixSeconds))
                    {
                        return false;
                    }
                }
                else if (expElement.ValueKind == JsonValueKind.String)
                {
                    if (!long.TryParse(expElement.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out expUnixSeconds))
                    {
                        return false;
                    }
                }
                else
                {
                    return false;
                }

                expiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(expUnixSeconds).UtcDateTime;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryDecodeJwtPayload(string jwtPayload, out string payloadJson)
        {
            payloadJson = string.Empty;
            if (string.IsNullOrWhiteSpace(jwtPayload))
            {
                return false;
            }

            try
            {
                var padded = jwtPayload.Replace('-', '+').Replace('_', '/');
                var remainder = padded.Length % 4;
                if (remainder > 0)
                {
                    padded = padded.PadRight(padded.Length + (4 - remainder), '=');
                }

                var bytes = Convert.FromBase64String(padded);
                payloadJson = Encoding.UTF8.GetString(bytes);
                return !string.IsNullOrWhiteSpace(payloadJson);
            }
            catch
            {
                return false;
            }
        }

        private static TResponse? DeserializeResponse<TResponse>(string responseBody)
        {
            if (typeof(TResponse) == typeof(string))
            {
                return (TResponse)(object)(responseBody ?? string.Empty);
            }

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

        private static string TruncateForLog(string? value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || maxLength <= 0)
            {
                return string.Empty;
            }

            return value.Length <= maxLength
                ? value
                : value.Substring(0, maxLength) + "...(truncated)";
        }
    }
}