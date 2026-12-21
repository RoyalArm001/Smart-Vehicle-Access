using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SmartVehicleAccess.Core.Hikvision;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Security;
using SmartVehicleAccess.Core.Storage;

namespace SmartVehicleAccess.Core.Services
{
    public sealed class ExternalSyncResult
    {
        public bool Success { get; init; }
        public int ImportedRequests { get; init; }
        public int DeduplicatedRequests { get; init; }
        public string Message { get; init; } = string.Empty;
        public string? ObservedCertSha256 { get; init; }
    }

    public sealed class ExternalApiClientService
    {
        private readonly LocalRepository _repo;
        private readonly ICredentialStore _creds;
        private readonly AccessCorrelationService _correlation;
        private readonly Func<OutboundApiConfig, Action<string>?, HttpClient> _clientFactory;

        public ExternalApiClientService(
            LocalRepository repo,
            ICredentialStore creds,
            AccessCorrelationService correlation,
            Func<OutboundApiConfig, Action<string>?, HttpClient>? clientFactory = null)
        {
            _repo = repo;
            _creds = creds;
            _correlation = correlation;
            _clientFactory = clientFactory ?? CreateHttpsClient;
        }

        public void SaveConfig(OutboundApiConfig config, string? newSecret)
        {
            if (!string.IsNullOrWhiteSpace(config.BaseUrl))
            {
                if (!Uri.TryCreate(config.BaseUrl.Trim(), UriKind.Absolute, out var uri)
                    || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("External API Base URL must use HTTPS (https://...).");
                }
                config.BaseUrl = uri.GetLeftPart(UriPartial.Authority);
            }

            if (string.IsNullOrWhiteSpace(config.SyncPath)) config.SyncPath = "/api/v1/access/authorized";
            if (!config.SyncPath.StartsWith("/")) config.SyncPath = "/" + config.SyncPath;

            _repo.SaveOutboundApiConfig(config);
            if (!string.IsNullOrEmpty(newSecret))
            {
                _creds.SetSecret("outbound:" + config.Id, newSecret);
            }
            _repo.AddAuditLog("OUTBOUND_API_SAVED", config.Id, $"BaseUrl={config.BaseUrl}; Auth={config.AuthMode}; Enabled={config.Enabled}");
        }

        public async Task<ExternalSyncResult> SyncNowAsync(CancellationToken ct = default)
        {
            var cfg = _repo.GetOutboundApiConfig();
            if (string.IsNullOrWhiteSpace(cfg.BaseUrl))
            {
                return new ExternalSyncResult { Success = false, Message = "External API Base URL is not configured." };
            }

            if (!Uri.TryCreate(cfg.BaseUrl, UriKind.Absolute, out var baseUri)
                || !string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return new ExternalSyncResult { Success = false, Message = "Only HTTPS endpoints are allowed for outbound API communication." };
            }

            string? secret = _creds.GetSecret("outbound:" + cfg.Id);
            if (string.IsNullOrEmpty(secret))
            {
                return new ExternalSyncResult { Success = false, Message = "Missing DPAPI-protected credential/secret for external API." };
            }

            var sw = Stopwatch.StartNew();
            string? observedCert = null;
            string path = cfg.SyncPath.StartsWith("/") ? cfg.SyncPath : "/" + cfg.SyncPath;

            try
            {
                using HttpClient client = _clientFactory(cfg, cert => observedCert = cert);
                using var req = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, path));

                string ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                string nonce = Guid.NewGuid().ToString("N");

                if (cfg.AuthMode == OutboundAuthMode.BearerToken)
                {
                    req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {secret}");
                }
                else if (cfg.AuthMode == OutboundAuthMode.ApiKeyHeader)
                {
                    req.Headers.TryAddWithoutValidation(string.IsNullOrWhiteSpace(cfg.HeaderName) ? "X-API-Key" : cfg.HeaderName, secret);
                }
                else
                {
                    string sig = ApiSecurityService.ComputeHmacSignatureHex(secret, "GET", path, ts, nonce, Array.Empty<byte>());
                    req.Headers.TryAddWithoutValidation("X-SVA-Timestamp", ts);
                    req.Headers.TryAddWithoutValidation("X-SVA-Nonce", nonce);
                    req.Headers.TryAddWithoutValidation("X-SVA-Signature", sig);
                }

                using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
                int statusCode = (int)resp.StatusCode;
                string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                if (!resp.IsSuccessStatusCode)
                {
                    string err = SensitiveDataRedactor.Redact($"HTTP {statusCode}: {body}", secret);
                    RecordOutboundResult(cfg, statusCode, false, sw.ElapsedMilliseconds, err);
                    return new ExternalSyncResult { Success = false, ObservedCertSha256 = observedCert, Message = err };
                }

                int imported = 0;
                int dedup = 0;
                using (JsonDocument doc = JsonDocument.Parse(body))
                {
                    JsonElement items = doc.RootElement.ValueKind == JsonValueKind.Array
                        ? doc.RootElement
                        : doc.RootElement.TryGetProperty("requests", out var rArr)
                            ? rArr
                            : doc.RootElement.TryGetProperty("items", out var iArr)
                                ? iArr
                                : default;

                    if (items.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in items.EnumerateArray())
                        {
                            string reqId = item.TryGetProperty("requestId", out var rid) ? rid.GetString() ?? "" : "";
                            string plate = item.TryGetProperty("licensePlate", out var pl) ? pl.GetString() ?? "" : "";
                            string doorOrCp = item.TryGetProperty("doorId", out var dr) ? dr.GetString() ?? "Main Gate" : "Main Gate";
                            string? extUser = item.TryGetProperty("externalUserId", out var eu) ? eu.GetString() : null;
                            DateTime reqTs = item.TryGetProperty("timestamp", out var tsEl) && DateTime.TryParse(tsEl.GetString(), out var parsedTs)
                                ? parsedTs.ToUniversalTime()
                                : DateTime.UtcNow;
                            int win = item.TryGetProperty("windowSeconds", out var wEl) && wEl.TryGetInt32(out int wi) ? wi : 60;

                            if (string.IsNullOrWhiteSpace(reqId) || string.IsNullOrWhiteSpace(plate)) continue;

                            var outcome = _correlation.SubmitAccessRequest(reqId, plate, doorOrCp, "OPEN", reqTs, win, extUser, "OUTBOUND_API");
                            if (outcome.Accepted)
                            {
                                if (outcome.Deduplicated) dedup++;
                                else imported++;
                            }
                        }
                    }
                }

                string msg = $"Synced from external API: {imported} imported, {dedup} deduplicated.";
                RecordOutboundResult(cfg, statusCode, true, sw.ElapsedMilliseconds, msg);
                return new ExternalSyncResult
                {
                    Success = true,
                    ImportedRequests = imported,
                    DeduplicatedRequests = dedup,
                    ObservedCertSha256 = observedCert,
                    Message = msg
                };
            }
            catch (Exception ex)
            {
                string safe = SensitiveDataRedactor.Redact(ex.Message, secret);
                RecordOutboundResult(cfg, 0, false, sw.ElapsedMilliseconds, safe);
                return new ExternalSyncResult
                {
                    Success = false,
                    ObservedCertSha256 = observedCert,
                    Message = safe
                };
            }
        }

        private void RecordOutboundResult(OutboundApiConfig cfg, int status, bool ok, long latencyMs, string msg)
        {
            cfg.LastSyncAtUtc = DateTime.UtcNow;
            cfg.LastStatus = ok ? $"OK ({status})" : $"ERROR ({status})";
            cfg.LastError = ok ? null : msg;
            _repo.SaveOutboundApiConfig(cfg);
            _repo.AddApiRequestLog(new ApiRequestLogRecord
            {
                Direction = "OUTBOUND",
                Method = "GET",
                Path = cfg.SyncPath,
                ClientId = cfg.Id,
                StatusCode = status,
                Ok = ok,
                LatencyMs = latencyMs,
                Summary = ok ? msg : null,
                ErrorMessage = ok ? null : msg
            });
        }

        private static HttpClient CreateHttpsClient(OutboundApiConfig cfg, Action<string>? onCert)
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false
            };

            string? expectedPin = DefaultHikvisionHttpClientFactory.NormalizeThumbprint(cfg.PinnedCertThumbprint);
            handler.ServerCertificateCustomValidationCallback = (req, cert, chain, sslErrors) =>
            {
                if (cert is null) return false;
                string actual = cert.GetCertHashString(HashAlgorithmName.SHA256);
                onCert?.Invoke(actual);
                if (!string.IsNullOrEmpty(expectedPin))
                {
                    return string.Equals(actual, expectedPin, StringComparison.OrdinalIgnoreCase);
                }
                return sslErrors == SslPolicyErrors.None;
            };

            return new HttpClient(handler, disposeHandler: true)
            {
                Timeout = TimeSpan.FromSeconds(15),
                MaxResponseContentBufferSize = 2 * 1024 * 1024
            };
        }
    }
}
