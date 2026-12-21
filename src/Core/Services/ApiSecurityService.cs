using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Security;
using SmartVehicleAccess.Core.Storage;

namespace SmartVehicleAccess.Core.Services
{
    public sealed class CreatedApiCredentials
    {
        public ApiClientRecord Client { get; init; } = new ApiClientRecord();
        public string PlainApiKey { get; init; } = string.Empty;
        public string PlainHmacSecret { get; init; } = string.Empty;
    }

    public sealed class ApiAuthDecision
    {
        public bool Authorized { get; init; }
        public int HttpStatus { get; init; } = 200;
        public string Reason { get; init; } = string.Empty;
        public ApiClientRecord? Client { get; init; }
    }

    public sealed class ApiSecurityService
    {
        private readonly LocalRepository _repo;
        private readonly ICredentialStore _creds;
        private readonly ConcurrentDictionary<string, Queue<DateTime>> _rateBuckets = new ConcurrentDictionary<string, Queue<DateTime>>();

        public ApiSecurityService(LocalRepository repo, ICredentialStore creds)
        {
            _repo = repo;
            _creds = creds;
        }

        public static string HashSha256Hex(string input)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(input);
            return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        }

        public static string ComputeHmacSignatureHex(
            string hmacSecret,
            string method,
            string path,
            string timestampIsoOrUnix,
            string nonce,
            byte[] bodyBytes)
        {
            string bodyHash = Convert.ToHexString(SHA256.HashData(bodyBytes)).ToLowerInvariant();
            string canonical = $"{method.ToUpperInvariant()}\n{path}\n{timestampIsoOrUnix}\n{nonce}\n{bodyHash}";
            byte[] keyBytes = Encoding.UTF8.GetBytes(hmacSecret);
            byte[] dataBytes = Encoding.UTF8.GetBytes(canonical);
            byte[] sig = HMACSHA256.HashData(keyBytes, dataBytes);
            return Convert.ToHexString(sig).ToLowerInvariant();
        }

        public CreatedApiCredentials CreateApiClient(
            string name,
            ApiRole role,
            bool requireHmac = true,
            int rateLimitPerMinute = 120,
            string allowedIps = "127.0.0.1,::1")
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Client name is required.", nameof(name));

            string apiKey = "sva_live_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            string hmacSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            string prefix = apiKey.Substring(0, 14) + "...";

            var client = new ApiClientRecord
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name.Trim(),
                Role = role,
                KeyPrefix = prefix,
                KeyHashSha256 = HashSha256Hex(apiKey),
                RequireHmac = requireHmac,
                RateLimitPerMinute = Math.Clamp(rateLimitPerMinute, 1, 5000),
                AllowedIps = string.IsNullOrWhiteSpace(allowedIps) ? "127.0.0.1,::1" : allowedIps.Trim(),
                Active = true,
                CreatedAtUtc = DateTime.UtcNow
            };

            _repo.UpsertApiClient(client);
            _creds.SetSecret("api-hmac:" + client.Id, hmacSecret);
            _repo.AddAuditLog("API_CLIENT_CREATED", client.Id, $"Name={client.Name}; Role={client.Role}; HMAC={client.RequireHmac}");

            return new CreatedApiCredentials
            {
                Client = client,
                PlainApiKey = apiKey,
                PlainHmacSecret = hmacSecret
            };
        }

        public void RevokeClient(string clientId)
        {
            var client = _repo.GetApiClient(clientId);
            if (client is null) return;
            client.Active = false;
            _repo.UpsertApiClient(client);
            _creds.DeleteSecret("api-hmac:" + clientId);
            _repo.AddAuditLog("API_CLIENT_REVOKED", clientId, $"Name={client.Name}");
        }

        public void DeleteClient(string clientId)
        {
            _creds.DeleteSecret("api-hmac:" + clientId);
            _repo.DeleteApiClient(clientId);
            _repo.AddAuditLog("API_CLIENT_DELETED", clientId);
        }

        public ApiAuthDecision AuthorizeRequest(
            string method,
            string path,
            IReadOnlyDictionary<string, string> headers,
            byte[] bodyBytes,
            string remoteIp,
            ApiRole minimumRole)
        {
            string? providedKey = GetHeader(headers, "X-API-Key");
            if (string.IsNullOrWhiteSpace(providedKey))
            {
                string? auth = GetHeader(headers, "Authorization");
                if (!string.IsNullOrWhiteSpace(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    providedKey = auth.Substring(7).Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(providedKey))
            {
                return new ApiAuthDecision { Authorized = false, HttpStatus = 401, Reason = "Missing X-API-Key or Bearer token." };
            }

            string candidateHash = HashSha256Hex(providedKey);
            var client = _repo.FindApiClientByKeyHash(candidateHash);
            if (client is null || !ConstantTimeEqualsHex(client.KeyHashSha256, candidateHash))
            {
                return new ApiAuthDecision { Authorized = false, HttpStatus = 401, Reason = "Invalid API key." };
            }

            if (!client.Active)
            {
                return new ApiAuthDecision { Authorized = false, HttpStatus = 403, Reason = "API client is revoked/inactive.", Client = client };
            }

            // IP allowlist verification
            if (!IsIpAllowed(client.AllowedIps, remoteIp))
            {
                return new ApiAuthDecision { Authorized = false, HttpStatus = 403, Reason = $"Remote IP '{remoteIp}' is not in client allowlist.", Client = client };
            }

            // Role verification
            if (client.Role < minimumRole)
            {
                return new ApiAuthDecision { Authorized = false, HttpStatus = 403, Reason = $"Role '{client.Role}' lacks permission for this endpoint.", Client = client };
            }

            // HMAC + replay nonce + timestamp check
            if (client.RequireHmac)
            {
                string? tsRaw = GetHeader(headers, "X-SVA-Timestamp");
                string? nonce = GetHeader(headers, "X-SVA-Nonce");
                string? sig = GetHeader(headers, "X-SVA-Signature");

                if (string.IsNullOrWhiteSpace(tsRaw) || string.IsNullOrWhiteSpace(nonce) || string.IsNullOrWhiteSpace(sig))
                {
                    return new ApiAuthDecision
                    {
                        Authorized = false,
                        HttpStatus = 401,
                        Reason = "HMAC signature headers (X-SVA-Timestamp, X-SVA-Nonce, X-SVA-Signature) are required.",
                        Client = client
                    };
                }

                if (!TryParseTimestamp(tsRaw, out DateTime tsUtc))
                {
                    return new ApiAuthDecision { Authorized = false, HttpStatus = 401, Reason = "Invalid X-SVA-Timestamp.", Client = client };
                }

                if (Math.Abs((DateTime.UtcNow - tsUtc).TotalSeconds) > 300)
                {
                    return new ApiAuthDecision { Authorized = false, HttpStatus = 401, Reason = "Request timestamp outside 300s replay window.", Client = client };
                }

                string? secret = _creds.GetSecret("api-hmac:" + client.Id);
                if (string.IsNullOrEmpty(secret))
                {
                    return new ApiAuthDecision { Authorized = false, HttpStatus = 401, Reason = "Missing DPAPI HMAC secret for client.", Client = client };
                }

                string expectedSig = ComputeHmacSignatureHex(secret, method, path, tsRaw, nonce, bodyBytes);
                if (!ConstantTimeEqualsHex(expectedSig, sig.Trim()))
                {
                    return new ApiAuthDecision { Authorized = false, HttpStatus = 401, Reason = "Invalid HMAC-SHA256 signature.", Client = client };
                }

                if (!_repo.TryConsumeApiNonce(client.Id, nonce.Trim(), DateTime.UtcNow.AddMinutes(10)))
                {
                    return new ApiAuthDecision { Authorized = false, HttpStatus = 409, Reason = "Replay detected: nonce already used.", Client = client };
                }
            }

            // Sliding-window rate limit
            if (!CheckRateLimit(client.Id, client.RateLimitPerMinute))
            {
                return new ApiAuthDecision { Authorized = false, HttpStatus = 429, Reason = $"Rate limit exceeded ({client.RateLimitPerMinute}/min).", Client = client };
            }

            return new ApiAuthDecision { Authorized = true, HttpStatus = 200, Client = client };
        }

        private bool CheckRateLimit(string clientId, int maxPerMin)
        {
            var q = _rateBuckets.GetOrAdd(clientId, _ => new Queue<DateTime>());
            DateTime now = DateTime.UtcNow;
            DateTime cutoff = now.AddMinutes(-1);
            lock (q)
            {
                while (q.Count > 0 && q.Peek() < cutoff) q.Dequeue();
                if (q.Count >= maxPerMin) return false;
                q.Enqueue(now);
                return true;
            }
        }

        private static bool IsIpAllowed(string allowlistCsv, string remoteIp)
        {
            if (string.IsNullOrWhiteSpace(allowlistCsv) || allowlistCsv.Trim() == "*") return true;
            var allowed = allowlistCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return allowed.Any(ip => string.Equals(ip, remoteIp, StringComparison.OrdinalIgnoreCase));
        }

        private static string? GetHeader(IReadOnlyDictionary<string, string> headers, string name)
        {
            foreach (var kv in headers)
            {
                if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            }
            return null;
        }

        private static bool TryParseTimestamp(string raw, out DateTime utc)
        {
            if (long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long unix))
            {
                utc = DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime;
                return true;
            }
            if (DateTime.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt))
            {
                utc = dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
                return true;
            }
            utc = DateTime.MinValue;
            return false;
        }

        private static bool ConstantTimeEqualsHex(string a, string b)
        {
            byte[] ba = Encoding.UTF8.GetBytes(a.ToLowerInvariant());
            byte[] bb = Encoding.UTF8.GetBytes(b.ToLowerInvariant());
            return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
        }
    }
}
