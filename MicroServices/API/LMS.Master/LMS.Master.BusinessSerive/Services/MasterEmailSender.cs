using LMS.Master.BusinessSerive.Data;
using LMS.Master.BusinessSerive.Interfaces;
using LMS.Master.DTO.Entity;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;
using System;
using System.Linq;
using System.Net.Mail;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.Services
{
    public sealed class MasterEmailSender : IMasterEmailSender
    {
        private readonly MasterDbContext _db;
        private readonly IConfiguration _configuration;
        private readonly ILogger<MasterEmailSender> _logger;
        private readonly IntegrationSettingsPayloadReader _payloadReader;

        public MasterEmailSender(
            MasterDbContext db,
            IConfiguration configuration,
            ILogger<MasterEmailSender> logger)
        {
            _db = db ?? throw new ArgumentNullException(nameof(db));
            _configuration = configuration;
            _logger = logger;
            _payloadReader = new IntegrationSettingsPayloadReader(configuration);
        }

        public async Task<MasterSmtpSettings> ResolveSettingsAsync(string tenantName, string storeCode, CancellationToken cancellationToken = default)
        {
            var settings = ReadGlobalSettings();
            var integration = await _db.TenantIntegrationSettings.AsNoTracking().FirstOrDefaultAsync(x =>
                x.TenantName == tenantName
                && x.StoreCode == storeCode
                && string.Equals(x.Category, "Email", StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.ProviderKey, "smtp", StringComparison.OrdinalIgnoreCase), cancellationToken);

            if (integration != null)
            {
                var tenantSettings = ReadTenantSettings(integration);
                if (tenantSettings.IsValid()) return tenantSettings;
                _logger?.LogWarning("Tenant SMTP integration is incomplete for Tenant {TenantName}, Store {StoreCode}. Falling back to global mail configuration.", tenantName, storeCode);
            }

            return settings;
        }

        public async Task SendAsync(string tenantName, string storeCode, string recipientEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(recipientEmail)) throw new ArgumentException("Recipient email is required.", nameof(recipientEmail));
            var recipient = new MailAddress(recipientEmail).Address;
            var settings = await ResolveSettingsAsync(tenantName, storeCode, cancellationToken);
            var errors = MasterSmtpSettings.Validate(settings);
            if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("Excel Laundry Services", settings.SenderEmail));
            message.To.Add(new MailboxAddress("Laundry Notification Recipient", recipient));
            message.Subject = subject ?? string.Empty;
            message.Body = new BodyBuilder { HtmlBody = htmlBody ?? string.Empty }.ToMessageBody();

            using var client = new MailKit.Net.Smtp.SmtpClient { Timeout = 30000 };
            var socketOption = settings.EnableSsl
                ? (settings.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls)
                : SecureSocketOptions.None;
            await client.ConnectAsync(settings.Host, settings.Port, socketOption, cancellationToken);
            await client.AuthenticateAsync(settings.Username, settings.Password, cancellationToken);
            await client.SendAsync(message, cancellationToken);
            await client.DisconnectAsync(true, cancellationToken);
        }

        private MasterSmtpSettings ReadGlobalSettings()
            => MasterSmtpSettings.FromConfiguration(_configuration);

        private MasterSmtpSettings ReadTenantSettings(TenantIntegrationSettingsEntity entity)
        {
            var payload = _payloadReader.Read(entity.EncryptedSettingsJson);
            var host = Public(payload, "Host", "Endpoint");
            var portText = Public(payload, "Port", "AccountId");
            var port = int.TryParse(portText, out var parsedPort) ? parsedPort : 0;
            return new MasterSmtpSettings
            {
                Host = host,
                Port = port,
                Username = Secret(payload, "Username", "ApiKey"),
                Password = Secret(payload, "Password", "Token", "Secret", "SecretKey"),
                SenderEmail = Public(payload, "From", "SenderId"),
                EnableSsl = ParseEnableSsl(Public(payload, "EnableSsl", "UseSsl", "Ssl", "Tls", "UseTls"), port)
            };
        }

        private string GetConfig(params string[] keys)
        {
            foreach (var key in keys)
            {
                var value = _configuration?[key];
                if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
            }
            return null;
        }

        private static string Public(IntegrationSettingsPayload payload, params string[] keys)
            => Find(payload.Public, keys);

        private static string Secret(IntegrationSettingsPayload payload, params string[] keys)
            => Find(payload.Secret, keys);

        private static string Find(System.Collections.Generic.Dictionary<string, string> values, params string[] keys)
        {
            foreach (var key in keys)
            {
                if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) return value.Trim();
            }
            return null;
        }

        private static bool ParseEnableSsl(string value, int port)
        {
            if (bool.TryParse(value, out var parsed)) return parsed;
            if (!string.IsNullOrWhiteSpace(value))
            {
                var normalized = value.Trim();
                if (normalized.Equals("1", StringComparison.OrdinalIgnoreCase)
                    || normalized.Equals("yes", StringComparison.OrdinalIgnoreCase)
                    || normalized.Equals("y", StringComparison.OrdinalIgnoreCase)
                    || normalized.Equals("on", StringComparison.OrdinalIgnoreCase)
                    || normalized.Equals("required", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return port == 465 || port == 587;
        }
    }
}
