using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LMS.Master.BusinessSerive.Services
{
    internal sealed class IntegrationSettingsPayload
    {
        public Dictionary<string, string> Public { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Secret { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    internal sealed class IntegrationSettingsPayloadReader
    {
        private readonly byte[] _encryptionKey;

        public IntegrationSettingsPayloadReader(IConfiguration configuration)
        {
            var material = configuration?["IntegrationSettings:EncryptionKey"];
            if (string.IsNullOrWhiteSpace(material))
            {
                material = configuration?.GetConnectionString("MasterDb") ?? string.Empty;
            }

            material = string.IsNullOrWhiteSpace(material)
                ? "LMS_Master_Default_Integration_Key"
                : material;

            using var sha256 = SHA256.Create();
            _encryptionKey = sha256.ComputeHash(Encoding.UTF8.GetBytes(material));
        }

        public IntegrationSettingsPayload Read(string encryptedPayload)
        {
            if (string.IsNullOrWhiteSpace(encryptedPayload))
            {
                return new IntegrationSettingsPayload();
            }

            try
            {
                var json = TryDecrypt(encryptedPayload);
                var payload = JsonSerializer.Deserialize<IntegrationSettingsPayload>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? new IntegrationSettingsPayload();

                payload.Public = Normalize(payload.Public);
                payload.Secret = Normalize(payload.Secret);

                if (payload.Public.Count == 0 && payload.Secret.Count == 0)
                {
                    using var document = JsonDocument.Parse(json);
                    payload.Public = ReadObject(document.RootElement, "Public", "PublicSettings");
                    payload.Secret = ReadObject(document.RootElement, "Secret", "SecretSettings");
                }

                return payload;
            }
            catch
            {
                return new IntegrationSettingsPayload();
            }
        }

        private string TryDecrypt(string value)
        {
            try
            {
                if (!value.Contains(':')) return value;
                var parts = value.Split(':');
                if (parts.Length != 2) return value;

                var iv = Convert.FromBase64String(parts[0]);
                var cipherBytes = Convert.FromBase64String(parts[1]);
                using var aes = Aes.Create();
                aes.Key = _encryptionKey;
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                using var decryptor = aes.CreateDecryptor();
                var plainBytes = decryptor.TransformFinalBlock(cipherBytes, 0, cipherBytes.Length);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch
            {
                return value;
            }
        }

        private static Dictionary<string, string> Normalize(Dictionary<string, string> source)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (source == null) return result;
            foreach (var item in source)
            {
                var key = item.Key?.Trim();
                if (!string.IsNullOrWhiteSpace(key)) result[key] = item.Value?.Trim();
            }
            return result;
        }

        private static Dictionary<string, string> ReadObject(JsonElement root, params string[] names)
        {
            if (root.ValueKind != JsonValueKind.Object) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in root.EnumerateObject())
            {
                if (!names.Any(name => string.Equals(name, property.Name, StringComparison.OrdinalIgnoreCase))
                    || property.Value.ValueKind != JsonValueKind.Object) continue;
                var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in property.Value.EnumerateObject()) result[item.Name.Trim()] = item.Value.ToString()?.Trim();
                return result;
            }
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }
}
