using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace LMSWebUI.Tests
{
    public sealed class McpHttpEndpointTests
    {
        private const string DefaultBaseUrl = "http://localhost:5000";
        private readonly HttpClient _client;

        public McpHttpEndpointTests()
        {
            _client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false
            });
        }

        [Fact]
        public async Task McpEndpoint_RejectsAnonymousRequest()
        {
            using var request = CreateJsonRpcRequest(
                "initialize",
                new
                {
                    protocolVersion = "2025-06-18",
                    capabilities = new { },
                    clientInfo = new { name = "LMSWebUI.Tests", version = "1.0" }
                });

            using var response = await _client.SendAsync(request);

            Assert.True(
                response.StatusCode == HttpStatusCode.Unauthorized
                || response.StatusCode == HttpStatusCode.Forbidden
                || ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400),
                $"Expected an authorization response but received {(int)response.StatusCode} {response.ReasonPhrase}.");
        }

        [Fact]
        public async Task AuthenticatedMcpClient_CanDiscoverAndInvokeRagTool()
        {
            var cookie = Environment.GetEnvironmentVariable("LMS_MCP_AUTH_COOKIE");
            if (string.IsNullOrWhiteSpace(cookie))
            {
                return;
            }

            using var initializeRequest = CreateJsonRpcRequest(
                "initialize",
                new
                {
                    protocolVersion = "2025-06-18",
                    capabilities = new { },
                    clientInfo = new { name = "LMSWebUI.Tests", version = "1.0" }
                },
                cookie);

            using var initializeResponse = await _client.SendAsync(initializeRequest);
            var initializeBody = await initializeResponse.Content.ReadAsStringAsync();
            Assert.True(initializeResponse.IsSuccessStatusCode, initializeBody);
            Assert.Contains("serverInfo", initializeBody, StringComparison.Ordinal);

            initializeResponse.Headers.TryGetValues("Mcp-Session-Id", out var sessionValues);
            var sessionId = sessionValues is null ? null : string.Join(string.Empty, sessionValues);

            using var listToolsRequest = CreateJsonRpcRequest(
                "tools/list",
                new { },
                cookie,
                sessionId,
                requestId: 2);

            using var listToolsResponse = await _client.SendAsync(listToolsRequest);
            var listToolsBody = await listToolsResponse.Content.ReadAsStringAsync();
            Assert.True(listToolsResponse.IsSuccessStatusCode, listToolsBody);
            Assert.Contains("search_laundry_knowledge", listToolsBody, StringComparison.Ordinal);

            using var callToolRequest = CreateJsonRpcRequest(
                "tools/call",
                new
                {
                    name = "search_laundry_knowledge",
                    arguments = new
                    {
                        question = "What laundry services are described in the uploaded documents?"
                    }
                },
                cookie,
                sessionId,
                requestId: 3);

            using var callToolResponse = await _client.SendAsync(callToolRequest);
            var callToolBody = await callToolResponse.Content.ReadAsStringAsync();
            Assert.True(callToolResponse.IsSuccessStatusCode, callToolBody);
            Assert.Contains("result", callToolBody, StringComparison.Ordinal);
        }

        private HttpRequestMessage CreateJsonRpcRequest(
            string method,
            object parameters,
            string? cookie = null,
            string? sessionId = null,
            int requestId = 1)
        {
            var request = new HttpRequestMessage(
                HttpMethod.Post,
                $"{GetBaseUrl()}/mcp");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

            if (!string.IsNullOrWhiteSpace(cookie))
            {
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
            }

            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                request.Headers.TryAddWithoutValidation("Mcp-Session-Id", sessionId);
            }

            var payload = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = requestId,
                method,
                @params = parameters
            });
            request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            return request;
        }

        private static string GetBaseUrl()
        {
            return (Environment.GetEnvironmentVariable("LMS_MCP_BASE_URL") ?? DefaultBaseUrl).TrimEnd('/');
        }
    }
}
