using LMS.Master.BusinessSerive.Interfaces;
using Microsoft.Extensions.Configuration;
using System.Collections.Generic;
using Xunit;

namespace LMS.Master.WebApi.Tests
{
    public class MasterEmailSenderConfigurationTests
    {
        [Fact]
        public void FromConfiguration_UsesGlobalMailConfigurationAndTlsDefault()
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string>
                {
                    ["MailConfiguration:Host"] = "smtp.example.test",
                    ["MailConfiguration:Port"] = "587",
                    ["MailConfiguration:Username"] = "sender@example.test",
                    ["MailConfiguration:Password"] = "not-used-for-network",
                    ["MailConfiguration:FromAddress"] = "notifications@example.test"
                })
                .Build();

            var settings = MasterSmtpSettings.FromConfiguration(configuration);

            Assert.Equal("smtp.example.test", settings.Host);
            Assert.Equal(587, settings.Port);
            Assert.True(settings.EnableSsl);
            Assert.Equal("notifications@example.test", settings.SenderEmail);
            Assert.Empty(MasterSmtpSettings.Validate(settings));
        }

        [Fact]
        public void Validate_RejectsIncompleteSettingsWithoutRevealingPassword()
        {
            var settings = new MasterSmtpSettings
            {
                Host = "smtp.example.test",
                Port = 0,
                Username = "sender@example.test",
                Password = "sensitive-value",
                SenderEmail = null
            };

            var errors = MasterSmtpSettings.Validate(settings);

            Assert.Contains("SMTP port is invalid.", errors);
            Assert.Contains("SMTP sender is required.", errors);
            Assert.DoesNotContain("sensitive-value", string.Join(" ", errors));
        }
    }
}
