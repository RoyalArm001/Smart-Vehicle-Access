using System;
using System.Collections.Generic;
using System.Linq;
using SmartVehicleAccess.Core.Models;

namespace SmartVehicleAccess.Core.Storage
{
    public sealed class ApiAndCorrelationSchemaMigration : IMigrationStep
    {
        public int Version => 2;
        public string Name => "ApiAndCorrelationSchema";

        public void Apply(SqliteDatabase db)
        {
            db.Exec(@"
CREATE TABLE IF NOT EXISTS api_clients (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    role INTEGER NOT NULL DEFAULT 2,
    key_prefix TEXT NOT NULL,
    key_hash TEXT NOT NULL,
    require_hmac INTEGER NOT NULL DEFAULT 1,
    rate_limit_per_min INTEGER NOT NULL DEFAULT 120,
    allowed_ips TEXT NOT NULL DEFAULT '127.0.0.1,::1',
    active INTEGER NOT NULL DEFAULT 1,
    last_used_at_utc TEXT NULL,
    last_status_code INTEGER NULL,
    created_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS api_nonces (
    client_id TEXT NOT NULL,
    nonce TEXT NOT NULL,
    expires_at_utc TEXT NOT NULL,
    PRIMARY KEY(client_id, nonce)
);

CREATE INDEX IF NOT EXISTS idx_api_nonces_exp ON api_nonces(expires_at_utc);

CREATE TABLE IF NOT EXISTS api_request_logs (
    id TEXT PRIMARY KEY,
    direction TEXT NOT NULL,
    method TEXT NOT NULL,
    path TEXT NOT NULL,
    client_id TEXT NULL,
    status_code INTEGER NOT NULL,
    ok INTEGER NOT NULL,
    latency_ms INTEGER NOT NULL DEFAULT 0,
    summary TEXT NULL,
    error_message TEXT NULL,
    created_at_utc TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_api_logs_time ON api_request_logs(created_at_utc DESC);

CREATE TABLE IF NOT EXISTS outbound_api_configs (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    base_url TEXT NOT NULL,
    sync_path TEXT NOT NULL,
    auth_mode INTEGER NOT NULL DEFAULT 2,
    header_name TEXT NOT NULL DEFAULT 'X-API-Key',
    pinned_cert_thumbprint TEXT NULL,
    enabled INTEGER NOT NULL DEFAULT 0,
    poll_interval_seconds INTEGER NOT NULL DEFAULT 30,
    last_sync_at_utc TEXT NULL,
    last_status TEXT NULL,
    last_error TEXT NULL,
    updated_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS access_requests (
    id TEXT PRIMARY KEY,
    license_plate TEXT NOT NULL,
    normalized_plate TEXT NOT NULL,
    checkpoint_name TEXT NOT NULL,
    door_id TEXT NOT NULL,
    command TEXT NOT NULL DEFAULT 'OPEN',
    external_user_id TEXT NULL,
    source TEXT NOT NULL DEFAULT 'API',
    status TEXT NOT NULL DEFAULT 'REQUEST_RECEIVED',
    requested_at_utc TEXT NOT NULL,
    expires_at_utc TEXT NOT NULL,
    opened_at_utc TEXT NULL,
    closed_at_utc TEXT NULL,
    vehicle_count INTEGER NOT NULL DEFAULT 0,
    created_at_utc TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_requests_status ON access_requests(status, expires_at_utc);
CREATE INDEX IF NOT EXISTS idx_requests_checkpoint ON access_requests(checkpoint_name, requested_at_utc DESC);

CREATE TABLE IF NOT EXISTS violations (
    id TEXT PRIMARY KEY,
    request_id TEXT NULL,
    passage_id TEXT NULL,
    camera_id TEXT NULL,
    checkpoint_name TEXT NOT NULL,
    kind TEXT NOT NULL,
    severity TEXT NOT NULL DEFAULT 'HIGH',
    review_status TEXT NOT NULL DEFAULT 'OPEN',
    expected_plate TEXT NULL,
    actual_plate TEXT NULL,
    details TEXT NULL,
    admin_comment TEXT NULL,
    reviewed_at_utc TEXT NULL,
    created_at_utc TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_violations_status ON violations(review_status, created_at_utc DESC);
");
        }
    }

    public sealed partial class LocalRepository
    {
        public List<ApiClientRecord> GetApiClients()
        {
            return Database.Query("SELECT * FROM api_clients ORDER BY created_at_utc DESC;")
                .Select(MapApiClient)
                .ToList();
        }

        public ApiClientRecord? GetApiClient(string id)
        {
            var rows = Database.Query("SELECT * FROM api_clients WHERE id=?1 LIMIT 1;", id);
            return rows.Count == 0 ? null : MapApiClient(rows[0]);
        }

        public ApiClientRecord? FindApiClientByKeyHash(string keyHashSha256)
        {
            var rows = Database.Query("SELECT * FROM api_clients WHERE key_hash=?1 LIMIT 1;", keyHashSha256);
            return rows.Count == 0 ? null : MapApiClient(rows[0]);
        }

        public void UpsertApiClient(ApiClientRecord client)
        {
            if (string.IsNullOrWhiteSpace(client.Id)) client.Id = Guid.NewGuid().ToString("N");
            Database.Execute(
                @"INSERT INTO api_clients(
                    id, name, role, key_prefix, key_hash, require_hmac,
                    rate_limit_per_min, allowed_ips, active, last_used_at_utc, last_status_code, created_at_utc)
                  VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12)
                  ON CONFLICT(id) DO UPDATE SET
                    name=excluded.name, role=excluded.role, key_prefix=excluded.key_prefix,
                    key_hash=excluded.key_hash, require_hmac=excluded.require_hmac,
                    rate_limit_per_min=excluded.rate_limit_per_min, allowed_ips=excluded.allowed_ips,
                    active=excluded.active, last_used_at_utc=excluded.last_used_at_utc,
                    last_status_code=excluded.last_status_code;",
                client.Id, client.Name, (int)client.Role, client.KeyPrefix, client.KeyHashSha256,
                client.RequireHmac ? 1 : 0, client.RateLimitPerMinute, client.AllowedIps,
                client.Active ? 1 : 0, client.LastUsedAtUtc, client.LastStatusCode, client.CreatedAtUtc);
        }

        public void DeleteApiClient(string clientId)
        {
            Database.Execute("DELETE FROM api_clients WHERE id=?1;", clientId);
        }

        public void UpdateApiClientUsage(string clientId, int statusCode)
        {
            Database.Execute(
                "UPDATE api_clients SET last_used_at_utc=?1, last_status_code=?2 WHERE id=?3;",
                DateTime.UtcNow, statusCode, clientId);
        }

        private static ApiClientRecord MapApiClient(SqliteRow r)
        {
            return new ApiClientRecord
            {
                Id = r.GetString("id"),
                Name = r.GetString("name"),
                Role = (ApiRole)r.GetInt("role", 2),
                KeyPrefix = r.GetString("key_prefix"),
                KeyHashSha256 = r.GetString("key_hash"),
                RequireHmac = r.GetBool("require_hmac", true),
                RateLimitPerMinute = r.GetInt("rate_limit_per_min", 120),
                AllowedIps = r.GetString("allowed_ips", "127.0.0.1,::1"),
                Active = r.GetBool("active", true),
                LastUsedAtUtc = r.GetNullableDateTimeUtc("last_used_at_utc"),
                LastStatusCode = r.GetNullableString("last_status_code") is null ? null : r.GetInt("last_status_code"),
                CreatedAtUtc = r.GetDateTimeUtc("created_at_utc")
            };
        }

        public bool TryConsumeApiNonce(string clientId, string nonce, DateTime expiresAtUtc)
        {
            DateTime now = DateTime.UtcNow;
            return Database.RunInTransaction(db =>
            {
                db.Execute("DELETE FROM api_nonces WHERE expires_at_utc < ?1;", now);
                int inserted = db.Execute(
                    "INSERT OR IGNORE INTO api_nonces(client_id, nonce, expires_at_utc) VALUES (?1, ?2, ?3);",
                    clientId, nonce, expiresAtUtc);
                return inserted == 1;
            });
        }

        public void AddApiRequestLog(ApiRequestLogRecord log)
        {
            Database.Execute(
                @"INSERT INTO api_request_logs(
                    id, direction, method, path, client_id, status_code, ok, latency_ms, summary, error_message, created_at_utc)
                  VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11);",
                log.Id, log.Direction, log.Method, log.Path, log.ClientId,
                log.StatusCode, log.Ok ? 1 : 0, log.LatencyMs, log.Summary, log.ErrorMessage, log.CreatedAtUtc);
        }

        public List<ApiRequestLogRecord> GetApiRequestLogs(bool errorsOnly = false, string? direction = null, int limit = 150)
        {
            var conds = new List<string>();
            var args = new List<object?>();
            int idx = 1;
            if (errorsOnly) conds.Add("ok=0");
            if (!string.IsNullOrWhiteSpace(direction) && direction != "ALL")
            {
                conds.Add($"direction=?{idx++}");
                args.Add(direction);
            }
            string where = conds.Count > 0 ? "WHERE " + string.Join(" AND ", conds) : "";
            args.Add(Math.Clamp(limit, 1, 1000));
            return Database.Query($"SELECT * FROM api_request_logs {where} ORDER BY created_at_utc DESC LIMIT ?{idx};", args.ToArray())
                .Select(r => new ApiRequestLogRecord
                {
                    Id = r.GetString("id"),
                    Direction = r.GetString("direction"),
                    Method = r.GetString("method"),
                    Path = r.GetString("path"),
                    ClientId = r.GetNullableString("client_id"),
                    StatusCode = r.GetInt("status_code"),
                    Ok = r.GetBool("ok"),
                    LatencyMs = r.GetLong("latency_ms"),
                    Summary = r.GetNullableString("summary"),
                    ErrorMessage = r.GetNullableString("error_message"),
                    CreatedAtUtc = r.GetDateTimeUtc("created_at_utc")
                })
                .ToList();
        }

        public OutboundApiConfig GetOutboundApiConfig(string id = "primary-auth")
        {
            var rows = Database.Query("SELECT * FROM outbound_api_configs WHERE id=?1 LIMIT 1;", id);
            if (rows.Count == 0) return new OutboundApiConfig { Id = id };
            var r = rows[0];
            return new OutboundApiConfig
            {
                Id = r.GetString("id"),
                Name = r.GetString("name"),
                BaseUrl = r.GetString("base_url"),
                SyncPath = r.GetString("sync_path"),
                AuthMode = (OutboundAuthMode)r.GetInt("auth_mode", 2),
                HeaderName = r.GetString("header_name", "X-API-Key"),
                PinnedCertThumbprint = r.GetNullableString("pinned_cert_thumbprint"),
                Enabled = r.GetBool("enabled"),
                PollIntervalSeconds = r.GetInt("poll_interval_seconds", 30),
                LastSyncAtUtc = r.GetNullableDateTimeUtc("last_sync_at_utc"),
                LastStatus = r.GetNullableString("last_status"),
                LastError = r.GetNullableString("last_error"),
                UpdatedAtUtc = r.GetDateTimeUtc("updated_at_utc")
            };
        }

        public void SaveOutboundApiConfig(OutboundApiConfig cfg)
        {
            DateTime now = DateTime.UtcNow;
            cfg.UpdatedAtUtc = now;
            Database.Execute(
                @"INSERT INTO outbound_api_configs(
                    id, name, base_url, sync_path, auth_mode, header_name, pinned_cert_thumbprint,
                    enabled, poll_interval_seconds, last_sync_at_utc, last_status, last_error, updated_at_utc)
                  VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12, ?13)
                  ON CONFLICT(id) DO UPDATE SET
                    name=excluded.name, base_url=excluded.base_url, sync_path=excluded.sync_path,
                    auth_mode=excluded.auth_mode, header_name=excluded.header_name,
                    pinned_cert_thumbprint=excluded.pinned_cert_thumbprint,
                    enabled=excluded.enabled, poll_interval_seconds=excluded.poll_interval_seconds,
                    last_sync_at_utc=excluded.last_sync_at_utc, last_status=excluded.last_status,
                    last_error=excluded.last_error, updated_at_utc=excluded.updated_at_utc;",
                cfg.Id, cfg.Name, cfg.BaseUrl, cfg.SyncPath, (int)cfg.AuthMode, cfg.HeaderName,
                cfg.PinnedCertThumbprint, cfg.Enabled ? 1 : 0, Math.Clamp(cfg.PollIntervalSeconds, 5, 3600),
                cfg.LastSyncAtUtc, cfg.LastStatus, cfg.LastError, now);
        }

        public AccessRequestRecord? GetAccessRequest(string id)
        {
            var rows = Database.Query("SELECT * FROM access_requests WHERE id=?1 LIMIT 1;", id);
            return rows.Count == 0 ? null : MapAccessRequest(rows[0]);
        }

        public List<AccessRequestRecord> GetAccessRequests(string? status = null, string? plateOrIdQuery = null, int limit = 200)
        {
            var conds = new List<string>();
            var args = new List<object?>();
            int idx = 1;
            if (!string.IsNullOrWhiteSpace(status) && status != "ALL")
            {
                conds.Add($"status=?{idx++}");
                args.Add(status);
            }
            if (!string.IsNullOrWhiteSpace(plateOrIdQuery))
            {
                string q = $"%{plateOrIdQuery.Trim()}%";
                conds.Add($"(id LIKE ?{idx} OR license_plate LIKE ?{idx + 1} OR normalized_plate LIKE ?{idx + 2} OR checkpoint_name LIKE ?{idx + 3})");
                args.Add(q); args.Add(q); args.Add(q.ToUpperInvariant()); args.Add(q);
                idx += 4;
            }
            string where = conds.Count > 0 ? "WHERE " + string.Join(" AND ", conds) : "";
            args.Add(Math.Clamp(limit, 1, 1000));
            return Database.Query($"SELECT * FROM access_requests {where} ORDER BY requested_at_utc DESC LIMIT ?{idx};", args.ToArray())
                .Select(MapAccessRequest)
                .ToList();
        }

        public void UpsertAccessRequest(AccessRequestRecord req)
        {
            DateTime now = DateTime.UtcNow;
            req.UpdatedAtUtc = now;
            Database.Execute(
                @"INSERT INTO access_requests(
                    id, license_plate, normalized_plate, checkpoint_name, door_id, command,
                    external_user_id, source, status, requested_at_utc, expires_at_utc,
                    opened_at_utc, closed_at_utc, vehicle_count, created_at_utc, updated_at_utc)
                  VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12, ?13, ?14, ?15, ?16)
                  ON CONFLICT(id) DO UPDATE SET
                    status=excluded.status, opened_at_utc=excluded.opened_at_utc,
                    closed_at_utc=excluded.closed_at_utc, vehicle_count=excluded.vehicle_count,
                    updated_at_utc=excluded.updated_at_utc;",
                req.Id, req.LicensePlate, req.NormalizedPlate, req.CheckpointName, req.DoorId,
                req.Command, req.ExternalUserId, req.Source, req.Status,
                req.RequestedAtUtc, req.ExpiresAtUtc, req.OpenedAtUtc, req.ClosedAtUtc,
                req.VehicleCount, req.CreatedAtUtc, now);
        }

        private static AccessRequestRecord MapAccessRequest(SqliteRow r)
        {
            return new AccessRequestRecord
            {
                Id = r.GetString("id"),
                LicensePlate = r.GetString("license_plate"),
                NormalizedPlate = r.GetString("normalized_plate"),
                CheckpointName = r.GetString("checkpoint_name"),
                DoorId = r.GetString("door_id"),
                Command = r.GetString("command"),
                ExternalUserId = r.GetNullableString("external_user_id"),
                Source = r.GetString("source"),
                Status = r.GetString("status"),
                RequestedAtUtc = r.GetDateTimeUtc("requested_at_utc"),
                ExpiresAtUtc = r.GetDateTimeUtc("expires_at_utc"),
                OpenedAtUtc = r.GetNullableDateTimeUtc("opened_at_utc"),
                ClosedAtUtc = r.GetNullableDateTimeUtc("closed_at_utc"),
                VehicleCount = r.GetInt("vehicle_count"),
                CreatedAtUtc = r.GetDateTimeUtc("created_at_utc"),
                UpdatedAtUtc = r.GetDateTimeUtc("updated_at_utc")
            };
        }

        public List<ViolationRecord> GetViolations(string? kind = null, string? reviewStatus = null, string? query = null, int limit = 300)
        {
            var conds = new List<string>();
            var args = new List<object?>();
            int idx = 1;
            if (!string.IsNullOrWhiteSpace(kind) && kind != "ALL")
            {
                conds.Add($"kind=?{idx++}");
                args.Add(kind);
            }
            if (!string.IsNullOrWhiteSpace(reviewStatus) && reviewStatus != "ALL")
            {
                conds.Add($"review_status=?{idx++}");
                args.Add(reviewStatus);
            }
            if (!string.IsNullOrWhiteSpace(query))
            {
                string q = $"%{query.Trim()}%";
                conds.Add($"(expected_plate LIKE ?{idx} OR actual_plate LIKE ?{idx + 1} OR details LIKE ?{idx + 2} OR checkpoint_name LIKE ?{idx + 3})");
                args.Add(q); args.Add(q); args.Add(q); args.Add(q);
                idx += 4;
            }
            string where = conds.Count > 0 ? "WHERE " + string.Join(" AND ", conds) : "";
            args.Add(Math.Clamp(limit, 1, 1000));
            return Database.Query($"SELECT * FROM violations {where} ORDER BY created_at_utc DESC LIMIT ?{idx};", args.ToArray())
                .Select(MapViolation)
                .ToList();
        }

        public void UpsertViolation(ViolationRecord v)
        {
            DateTime now = DateTime.UtcNow;
            if (string.IsNullOrWhiteSpace(v.Id)) v.Id = Guid.NewGuid().ToString("N");
            v.UpdatedAtUtc = now;
            Database.Execute(
                @"INSERT INTO violations(
                    id, request_id, passage_id, camera_id, checkpoint_name, kind, severity,
                    review_status, expected_plate, actual_plate, details, admin_comment,
                    reviewed_at_utc, created_at_utc, updated_at_utc)
                  VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12, ?13, ?14, ?15)
                  ON CONFLICT(id) DO UPDATE SET
                    severity=excluded.severity, review_status=excluded.review_status,
                    admin_comment=excluded.admin_comment, reviewed_at_utc=excluded.reviewed_at_utc,
                    updated_at_utc=excluded.updated_at_utc;",
                v.Id, v.RequestId, v.PassageId, v.CameraId, v.CheckpointName,
                v.Kind, v.Severity, v.ReviewStatus, v.ExpectedPlate, v.ActualPlate,
                v.Details, v.AdminComment, v.ReviewedAtUtc, v.CreatedAtUtc, now);
        }

        private static ViolationRecord MapViolation(SqliteRow r)
        {
            return new ViolationRecord
            {
                Id = r.GetString("id"),
                RequestId = r.GetNullableString("request_id"),
                PassageId = r.GetNullableString("passage_id"),
                CameraId = r.GetNullableString("camera_id"),
                CheckpointName = r.GetString("checkpoint_name"),
                Kind = r.GetString("kind"),
                Severity = r.GetString("severity"),
                ReviewStatus = r.GetString("review_status"),
                ExpectedPlate = r.GetNullableString("expected_plate"),
                ActualPlate = r.GetNullableString("actual_plate"),
                Details = r.GetNullableString("details"),
                AdminComment = r.GetNullableString("admin_comment"),
                ReviewedAtUtc = r.GetNullableDateTimeUtc("reviewed_at_utc"),
                CreatedAtUtc = r.GetDateTimeUtc("created_at_utc"),
                UpdatedAtUtc = r.GetDateTimeUtc("updated_at_utc")
            };
        }
    }
}
