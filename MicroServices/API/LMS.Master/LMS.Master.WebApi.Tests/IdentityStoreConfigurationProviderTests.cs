using LMS.Master.BusinessSerive.Services;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class IdentityStoreConfigurationProviderTests
    {
        [Fact]
        public async Task GetConfigurationJsonAsync_SendsShortLivedBearerServiceToken()
        {
            var handler = new CapturingHandler();
            var provider = CreateProvider(handler);

            var result = await provider.GetConfigurationJsonAsync("tenant@example.test", "store 1");

            Assert.Equal("{\"ProcessingTeamEmail\":\"processing@example.test\"}", result);
            Assert.Equal("Bearer", handler.AuthorizationScheme);
            Assert.NotNull(handler.AuthorizationParameter);
            var token = new JwtSecurityTokenHandler().ReadJwtToken(handler.AuthorizationParameter);
            Assert.Equal("issuer.test", token.Issuer);
            Assert.Equal("audience.test", token.Audiences.Single());
            Assert.Equal("lms-master-api", token.Subject);
            Assert.True(token.ValidTo > DateTime.UtcNow.AddMinutes(4));
            Assert.Contains("tenant%40example.test", handler.RequestUri.Query);
            Assert.Contains("store%201", handler.RequestUri.Query);
        }

        [Fact]
        public async Task GetConfigurationJsonAsync_AcceptsIdentityApiCamelCaseResponse()
        {
            var handler = new CapturingHandler
            {
                ResponseBody = "{\"statusCode\":\"200\",\"configurationJson\":\"{\\\"ProcessingTeamEmail\\\":\\\"processing@example.test\\\"}\",\"message\":\"\"}"
            };
            var provider = CreateProvider(handler);

            var result = await provider.GetConfigurationJsonAsync("tenant@example.test", "store-1");

            Assert.Equal("{\"ProcessingTeamEmail\":\"processing@example.test\"}", result);
        }

        [Fact]
        public async Task GetConfigurationJsonAsync_FailsClosedWhenJwtSettingsAreMissing()
        {
            var handler = new CapturingHandler();
            var provider = new IdentityStoreConfigurationProvider(
                new HttpClient(handler) { BaseAddress = new Uri("https://identity.test/") },
                new ConfigurationBuilder().Build());

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                provider.GetConfigurationJsonAsync("tenant@example.test", "store-1"));

            Assert.Equal("Identity API service authentication is not configured.", exception.Message);
            Assert.Null(handler.RequestUri);
        }

        private static IdentityStoreConfigurationProvider CreateProvider(CapturingHandler handler)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["Jwt:Issuer"] = "issuer.test",
                    ["Jwt:Audience"] = "audience.test",
                    ["Jwt:SigningKey"] = "01234567890123456789012345678901"
                })
                .Build();

            return new IdentityStoreConfigurationProvider(
                new HttpClient(handler) { BaseAddress = new Uri("https://identity.test/") },
                configuration);
        }

        private sealed class CapturingHandler : HttpMessageHandler
        {
            public string ResponseBody { get; set; } = "{\"ConfigurationJson\":\"{\\\"ProcessingTeamEmail\\\":\\\"processing@example.test\\\"}\"}";
            public Uri RequestUri { get; private set; }
            public string AuthorizationScheme { get; private set; }
            public string AuthorizationParameter { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                RequestUri = request.RequestUri;
                AuthorizationScheme = request.Headers.Authorization?.Scheme;
                AuthorizationParameter = request.Headers.Authorization?.Parameter;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(ResponseBody)
                });
            }
        }
    }
}
