using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LMS.Master.BusinessSerive.Interfaces
{
    public interface IMasterEmailSender
    {
        Task SendAsync(
            string tenantName,
            string storeCode,
            string recipientEmail,
            string subject,
            string htmlBody,
            CancellationToken cancellationToken = default);
    }

    public sealed class MasterSmtpSettings
    {
        public string Host { get; set; }
        public int Port { get; set; }
        public bool EnableSsl { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public string SenderEmail { get; set; }

        public bool IsValid()
            => !string.IsNullOrWhiteSpace(Host)
                && Port > 0
                && !string.IsNullOrWhiteSpace(Username)
                && !string.IsNullOrWhiteSpace(Password)
                && !string.IsNullOrWhiteSpace(SenderEmail);

        public static IReadOnlyList<string> Validate(MasterSmtpSettings settings)
        {
            var errors = new List<string>();
            if (settings == null)
            {
                errors.Add("SMTP settings are missing.");
                return errors;
            }

            if (string.IsNullOrWhiteSpace(settings.Host)) errors.Add("SMTP host is required.");
            if (settings.Port <= 0 || settings.Port > 65535) errors.Add("SMTP port is invalid.");
            if (string.IsNullOrWhiteSpace(settings.Username)) errors.Add("SMTP username is required.");
            if (string.IsNullOrWhiteSpace(settings.Password)) errors.Add("SMTP password is required.");
            if (string.IsNullOrWhiteSpace(settings.SenderEmail)) errors.Add("SMTP sender is required.");
            return errors;
        }

        public static MasterSmtpSettings FromConfiguration(Microsoft.Extensions.Configuration.IConfiguration configuration)
        {
            string Get(params string[] keys)
            {
                foreach (var key in keys)
                {
                    var value = configuration?[key];
                    if (!string.IsNullOrWhiteSpace(value)) return value.Trim();
                }
                return null;
            }

            var username = Get("MailConfiguration:Username");
            var portText = Get("MailConfiguration:Port");
            var port = int.TryParse(portText, out var parsedPort) && parsedPort > 0 ? parsedPort : 587;
            var sslText = Get("MailConfiguration:EnableSsl");
            var ssl = bool.TryParse(sslText, out var parsedSsl)
                ? parsedSsl
                : port == 465 || port == 587;

            return new MasterSmtpSettings
            {
                Host = Get("MailConfiguration:Host", "MailConfiguration:SmtpServer"),
                Port = port,
                Username = username,
                Password = Get("MailConfiguration:Password"),
                SenderEmail = Get("MailConfiguration:FromAddress", "MailConfiguration:MailFrom", "MailConfiguration:Sender") ?? username,
                EnableSsl = ssl
            };
        }
    }
}
