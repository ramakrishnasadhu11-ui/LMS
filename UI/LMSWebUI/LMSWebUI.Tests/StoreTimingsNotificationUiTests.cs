using System;
using System.IO;
using System.Threading.Tasks;
using LMSWebUI.Models.Admin;
using LMSWebUI.Services;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace LMSWebUI.Tests
{
    public class StoreTimingsNotificationUiTests
    {
        [Fact]
        public void StoreTimingsView_DisplaysOnlyProcessingTeamRecipient()
        {
            var view = File.ReadAllText(FindStoreTimingsView());

            Assert.Contains("asp-for=\"ProcessingTeamEmail\"", view);
            Assert.Contains("for=\"ProcessingTeamEmail\"", view);
            Assert.Contains("type=\"email\"", view);
            Assert.DoesNotContain("asp-for=\"StoreAdminEmail\"", view);
            Assert.DoesNotContain("asp-for=\"StoreManagerEmail\"", view);
            Assert.Contains("Configure an optional store email address for internal garment inspection and processing notifications. Customer invoice emails are not affected.", view);
        }

        [Fact]
        public async Task StoreConfigurationService_LoadsAndSavesProcessingTeamEmailPerStore()
        {
            var api = new InMemoryLoginApiClient();
            var service = new StoreConfigurationService(api, new MemoryCache(new MemoryCacheOptions()));

            var save = await service.SaveAsync(new StoreConfigurationViewModel
            {
                TenantName = "tenant@example.com",
                StoreCode = "STORE-1",
                ProcessingTeamEmail = "processing@example.com"
            });

            Assert.True(save.Success);
            var loaded = await service.LoadAsync("tenant@example.com", "STORE-1");
            Assert.Equal("processing@example.com", loaded.ProcessingTeamEmail);
        }

        private static string FindStoreTimingsView()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory != null)
            {
                var candidate = Path.Combine(directory.FullName, "LMSWebUI", "Views", "Customer", "StoreTimings.cshtml");
                if (File.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }

            throw new FileNotFoundException("StoreTimings.cshtml could not be located.");
        }
    }
}
