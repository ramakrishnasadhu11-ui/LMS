using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lamar;
using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.BusinessSerive.Services;
using LMS.Master.WebApi.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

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

            lamarRegistryContainer.AddScoped<IHttpContextAccessor, HttpContextAccessor>();
            lamarRegistryContainer
                 .ForConcreteType<CustomerController>().Configure
                 .Scoped()
                     .Ctor<ICustomer>().Is<Customerservice>()
                     .Transient();

        }
    }
}
