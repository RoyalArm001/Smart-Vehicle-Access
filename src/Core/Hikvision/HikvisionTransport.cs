using System;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SmartVehicleAccess.Core.Hikvision
{
    public interface IHikvisionHttpClientFactory
    {
        HttpClient CreateClient(
            Uri baseUri,
            string username,
            string password,
            string? pinnedCertThumbprint,
            TimeSpan timeout,
            Action<string>? onCertificateSeen = null);
    }

    public sealed class DefaultHikvisionHttpClientFactory : IHikvisionHttpClientFactory
    {
        public HttpClient CreateClient(
            Uri baseUri,
            string username,
            string password,
            string? pinnedCertThumbprint,
            TimeSpan timeout,
            Action<string>? onCertificateSeen = null)
        {
            if (!string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Only HTTPS transport is permitted for camera communication.");
            }

            var credentials = new CredentialCache();
            credentials.Add(baseUri, "Digest", new NetworkCredential(username, password));

            var handler = new HttpClientHandler
            {
                Credentials = credentials,
                PreAuthenticate = false,
                AllowAutoRedirect = false,
                UseProxy = false
            };

            string? expectedPin = NormalizeThumbprint(pinnedCertThumbprint);

            handler.ServerCertificateCustomValidationCallback = (request, cert, chain, sslErrors) =>
            {
                if (cert is null) return false;
                string actualSha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);
                onCertificateSeen?.Invoke(actualSha256);

                if (!string.IsNullOrEmpty(expectedPin))
                {
                    return string.Equals(actualSha256, expectedPin, StringComparison.OrdinalIgnoreCase);
                }

                // Strict TLS validation against OS trust store
                return sslErrors == SslPolicyErrors.None;
            };

            return new HttpClient(handler, disposeHandler: true)
            {
                BaseAddress = baseUri,
                Timeout = timeout,
                MaxResponseContentBufferSize = 4 * 1024 * 1024
            };
        }

        public static string? NormalizeThumbprint(string? thumbprint)
        {
            if (string.IsNullOrWhiteSpace(thumbprint)) return null;
            return thumbprint.Replace(":", "", StringComparison.Ordinal)
                             .Replace(" ", "", StringComparison.Ordinal)
                             .Trim()
                             .ToUpperInvariant();
        }
    }
}
