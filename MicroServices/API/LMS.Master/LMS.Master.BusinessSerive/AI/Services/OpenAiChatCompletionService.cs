using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.DTO.AI;
using Microsoft.Extensions.Options;

namespace LMS.Master.BusinessSerive.AI.Services
{
    public sealed class OpenAiChatCompletionService : IChatCompletionService
    {
        private readonly HttpClient _httpClient;
        private readonly AiIntegrationOptions _options;

        public OpenAiChatCompletionService(
            HttpClient httpClient,
            IOptions<AiIntegrationOptions> options)
        {
            _httpClient = httpClient;
            _options = options.Value;
        }

        public async Task<string> CompleteAsync(
            IReadOnlyList<ChatMessage> messages,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(messages);
            if (messages.Count == 0)
            {
                throw new ArgumentException("At least one chat message is required.", nameof(messages));
            }

            if (string.IsNullOrWhiteSpace(_options.ApiKey))
            {
                throw new InvalidOperationException("The OpenAI API key is not configured.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, "chat/completions");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            request.Content = JsonContent.Create(new
            {
                model = _options.ChatModel,
                messages,
                temperature = 0.1
            });

            using var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var safeError = responseBody.Length > 1000
                    ? responseBody[..1000]
                    : responseBody;
                throw new HttpRequestException(
                    $"OpenAI chat request failed with {(int)response.StatusCode}: {safeError}");
            }

            using var json = JsonDocument.Parse(responseBody);
            var content = json.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();

            if (string.IsNullOrWhiteSpace(content))
            {
                throw new InvalidOperationException("OpenAI returned an empty chat response.");
            }

            return content.Trim();
        }
    }
}
