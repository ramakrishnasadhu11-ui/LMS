using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lamar;
using LMS.Master.BusinessSerive.AI;
using LMS.Master.BusinessSerive.AI.Interfaces;
using LMS.Master.BusinessSerive.AI.Services;
using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.BusinessSerive.Services;
using LMS.Master.WebApi.Controllers;
using LMS.Master.WebApi.Services.MCP;
using LMS.Master.WebApi.Services.AI;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LMS.Master.WebApi
{
        public class LamarConfig
       {
           public static void RegisterContainer(ServiceRegistry lamarRegistryContainer)
        {
            lamarRegistryContainer.AddTransient<ICustomer, Customerservice>();
            lamarRegistryContainer.AddScoped<INotificationOutboxService, NotificationOutboxService>();
             lamarRegistryContainer.AddScoped<IMasterEmailSender, MasterEmailSender>();
             lamarRegistryContainer.AddScoped<IInspectionNotificationDataReader, MasterInspectionNotificationDataReader>();
             lamarRegistryContainer.AddScoped<IInspectionNotificationDispatcher, InspectionNotificationDispatcher>();
            lamarRegistryContainer.AddScoped<IDocumentIntakeService, DocumentIntakeService>();
            lamarRegistryContainer.AddScoped<IDocumentIngestionStore, DocumentIngestionStore>();
            lamarRegistryContainer.AddScoped<IDocumentChunkRetriever, DocumentChunkRetriever>();
            lamarRegistryContainer.AddScoped<IDocumentTextExtractor, DocumentTextExtractor>();
            lamarRegistryContainer.AddScoped<IDocumentChunker, DocumentChunker>();
            lamarRegistryContainer.AddScoped<IRagService, RagService>();
            lamarRegistryContainer.AddScoped<IHybridAiAnswerService, HybridAiAnswerService>();
            lamarRegistryContainer.AddScoped<IScopedLaundryPricingService, ScopedLaundryPricingService>();
            lamarRegistryContainer.AddScoped<IBusinessAnalyticsService, ScopedBusinessAnalyticsService>();
            lamarRegistryContainer.AddScoped<ICustomerInsightsService, ScopedCustomerInsightsService>();
            lamarRegistryContainer.AddScoped<LaundryRagMcpTools>();
            lamarRegistryContainer.AddScoped<LaundryPricingMcpTools>();
            lamarRegistryContainer.AddHttpClient<IEmbeddingService, OpenAiEmbeddingService>((serviceProvider, client) =>
            {
                var options = serviceProvider.GetRequiredService<IOptions<AiIntegrationOptions>>().Value;
                if (!string.IsNullOrWhiteSpace(options.OpenAiBaseUrl))
                {
                    client.BaseAddress = new Uri(options.OpenAiBaseUrl.TrimEnd('/') + "/");
                }
            })
            .RedactLoggedHeaders(new[] { "Authorization" });
            lamarRegistryContainer.AddHttpClient<IChatCompletionService, OpenAiChatCompletionService>((serviceProvider, client) =>
            {
                var options = serviceProvider.GetRequiredService<IOptions<AiIntegrationOptions>>().Value;
                if (!string.IsNullOrWhiteSpace(options.OpenAiBaseUrl))
                {
                    client.BaseAddress = new Uri(options.OpenAiBaseUrl.TrimEnd('/') + "/");
                }
            })
            .RedactLoggedHeaders(new[] { "Authorization" });
             lamarRegistryContainer.AddHttpClient<IStoreConfigurationProvider, IdentityStoreConfigurationProvider>((serviceProvider, client) =>
             {
                 var configuration = serviceProvider.GetService<Microsoft.Extensions.Configuration.IConfiguration>();
                  var baseUrl = configuration?["Services:Identity:BaseUrl"]
                      ?? configuration?["IntegrationSettings:IdentityApiBaseUrl"];
                 if (!string.IsNullOrWhiteSpace(baseUrl))
                 {
                     client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
                 }
              })
              .RedactLoggedHeaders(new[] { "Authorization" });

            lamarRegistryContainer.AddHttpContextAccessor();
            lamarRegistryContainer.AddScoped<ITenantContext, AuthenticatedTenantContext>();
            lamarRegistryContainer
                 .ForConcreteType<CustomerController>().Configure
                 .Scoped()
                     .Ctor<ICustomer>().Is<Customerservice>()
                     .Transient();

        }
    }
}
