using LMS.Master.WebApi.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class InspectionNotificationWorkerTests
    {
        [Theory]
        [InlineData(null, "store-1")]
        [InlineData("tenant-1", null)]
        [InlineData("", "store-1")]
        [InlineData("tenant-1", " ")]
        public async Task MissingConfiguredScope_DoesNotCreateProcessingScope(string tenantName, string storeCode)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["InspectionWorker:TenantName"] = tenantName,
                    ["InspectionWorker:StoreCode"] = storeCode
                })
                .Build();
            var scopeFactory = new CountingScopeFactory();
            var worker = new InspectionNotificationWorker(configuration, scopeFactory, NullLogger<InspectionNotificationWorker>.Instance);
            using var cancellation = new CancellationTokenSource(50);

            await worker.StartAsync(cancellation.Token);
            await worker.StopAsync(CancellationToken.None);

            Assert.Equal(0, scopeFactory.CreateScopeCalls);
        }

        private sealed class CountingScopeFactory : IServiceScopeFactory
        {
            public int CreateScopeCalls { get; private set; }

            public IServiceScope CreateScope()
            {
                CreateScopeCalls++;
                throw new Xunit.Sdk.XunitException("A processing scope must not be created when configuration is missing.");
            }
        }
    }
}
