using System;
using LMSClientFactory.Helper;
using LMSWebUI.Models.AI;
using LMSWebUI.Services;
using LMSWebUI.Services.AI;
using LMSWebUI.Services.MCP;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace LMSWebUI
{
    public static class ServiceExtensions
    {
        /// <summary>
        /// Register All the Components with this Extension Method, All the Business Services and Repositories used in this Project
        /// must be registered here for Enabling Dependency Injection
        /// </summary>
        /// <param name="services"></param>
        /// <param name="configuration"></param>
        /// <returns>Service Collection</returns>
        public static IServiceCollection RegisterServices(
            this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<ServiceEndpointsOptions>(configuration.GetSection("Services"));
            services.Configure<AiIntegrationOptions>(configuration.GetSection("AI"));
            services.AddScoped<ITenantContext, AuthenticatedTenantContext>();
            services.AddScoped<IDocumentIntakeService, DocumentIntakeService>();
            services.AddScoped<IDocumentIngestionStore, DocumentIngestionStore>();
            services.AddScoped<IDocumentChunkRetriever, DocumentChunkRetriever>();
            services.AddScoped<IRagService, RagService>();
            services.AddMcpServer()
                .WithHttpTransport()
                .WithTools<LaundryRagMcpTools>();
            services.AddHttpClient<IEmbeddingService, OpenAiEmbeddingService>(client =>
            {
                client.BaseAddress = GetOpenAiBaseAddress(configuration);
                client.Timeout = TimeSpan.FromMinutes(2);
            });
            services.AddHttpClient<IChatCompletionService, OpenAiChatCompletionService>(client =>
            {
                client.BaseAddress = GetOpenAiBaseAddress(configuration);
                client.Timeout = TimeSpan.FromMinutes(2);
            });
            services.AddSingleton<IDocumentTextExtractor, DocumentTextExtractor>();
            services.AddSingleton<IDocumentChunker, DocumentChunker>();
            services.AddTransient<ILoginApiClient, LoginApiClient>();
            services.AddTransient<ICustomerApiClient, CustomerApiClient>();
            services.AddTransient<IAiMasterApiClient, AiMasterApiClient>();
            services.AddTransient<IStoreConfigurationService, StoreConfigurationService>();
            services.AddSingleton<ICustomerPhoneService, CustomerPhoneService>();
            // Currency resolution service and caching
            services.AddMemoryCache();
            services.AddScoped<ICurrencyService, CurrencyService>();
            return services;
        }

        private static Uri GetOpenAiBaseAddress(IConfiguration configuration)
        {
            var configuredUrl = configuration["AI:OpenAiBaseUrl"];
            return Uri.TryCreate(configuredUrl, UriKind.Absolute, out var baseAddress)
                ? baseAddress
                : new Uri("https://api.openai.com/v1/");
        }


    }
}
