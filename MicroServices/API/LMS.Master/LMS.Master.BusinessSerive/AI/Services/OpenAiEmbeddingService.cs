using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LMS.Master.BusinessSerive.AI.Interfaces;
using Microsoft.Extensions.Options;

namespace LMS.Master.BusinessSerive.AI.Services
{
    public sealed class OpenAiEmbeddingService : IEmbeddingService
    {
        private readonly HttpClient _httpClient;
        private readonly AiIntegrationOptions _options;

        public OpenAiEmbeddingService(
            HttpClient httpClient,
            IOptions<AiIntegrationOptions> options)
        {
            _httpClient = httpClient;
            _options = options.Value;
        }

        public async Task<IReadOnlyList<float[]>> CreateEmbeddingsAsync(
            IReadOnlyList<string> inputs,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(inputs);
            if (inputs.Count == 0)
            {
                return Array.Empty<float[]>();
            }

            if (string.IsNullOrWhiteSpace(_options.ApiKey))
            {
                throw new InvalidOperationException("The OpenAI API key is not configured.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, "embeddings");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
            request.Content = JsonContent.Create(new
            {
                model = _options.EmbeddingModel,
                input = inputs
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
                    $"OpenAI embeddings request failed with {(int)response.StatusCode}: {safeError}");
            }

            using var json = JsonDocument.Parse(responseBody);
            var data = json.RootElement.GetProperty("data")
                .EnumerateArray()
                .Select(item => new
                {
                    Index = item.GetProperty("index").GetInt32(),
                    Embedding = item.GetProperty("embedding")
                        .EnumerateArray()
                        .Select(value => value.GetSingle())
                        .ToArray()
                })
                .OrderBy(item => item.Index)
                .ToList();

            if (data.Count != inputs.Count || data.Any(item => item.Embedding.Length == 0))
            {
                throw new InvalidOperationException("OpenAI returned an incomplete embedding response.");
            }

            return data.Select(item => item.Embedding).ToList();
        }
    }
}
