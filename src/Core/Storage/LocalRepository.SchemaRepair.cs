using System;
using System.Collections.Generic;
using System.Linq;
using SmartVehicleAccess.Core.Models;

namespace SmartVehicleAccess.Core.Storage
{
    public sealed class DatabaseBootstrapReport
    {
        public bool CreatedNewDatabase { get; set; }
        public bool RecoveredFromCorruption { get; set; }
        public string? QuarantinedCorruptPath { get; set; }
        public bool IntegrityOk { get; set; }
        public int VerifiedTablesCount { get; set; }
        public List<string> CreatedTables { get; } = new List<string>();
        public List<string> AddedColumns { get; } = new List<string>();
        public List<string> FilledDefaults { get; } = new List<string>();
        public int RowsRepaired { get; set; }
        public DateTime CheckedAtUtc { get; set; } = DateTime.UtcNow;

        public bool HasRepairs =>
            RecoveredFromCorruption
            || CreatedTables.Count > 0
            || AddedColumns.Count > 0
            || FilledDefaults.Count > 0
            || RowsRepaired > 0;

        public string Summary =>
            $"Integrity={(IntegrityOk ? "OK" : "FAIL")} · Tables={VerifiedTablesCount} · " +
            $"NewDB={CreatedNewDatabase} · CreatedTables={CreatedTables.Count} · AddedCols={AddedColumns.Count} · " +
            $"FilledDefaults={FilledDefaults.Count} · RowsRepaired={RowsRepaired}" +
            (RecoveredFromCorruption ? $" · RecoveredCorrupt={QuarantinedCorruptPath}" : "");
    }

    public sealed partial class LocalRepository
    {
        private readonly record struct ExpectedColumnSpec(string Name, string Definition);

        private static readonly (string Table, ExpectedColumnSpec[] Columns)[] ExpectedSchemaSpecs =
        {
            ("schema_migrations", new ExpectedColumnSpec[]
            {
                new("version", "INTEGER PRIMARY KEY"),
                new("name", "TEXT NOT NULL DEFAULT ''"),
                new("applied_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("app_settings", new ExpectedColumnSpec[]
            {
                new("key", "TEXT PRIMARY KEY"),
                new("value", "TEXT NOT NULL DEFAULT ''"),
                new("updated_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("doors", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("name", "TEXT NOT NULL DEFAULT ''"),
                new("host", "TEXT NOT NULL DEFAULT ''"),
                new("checkpoint_name", "TEXT NOT NULL DEFAULT 'Main Gate'"),
                new("status", "TEXT NOT NULL DEFAULT 'Unverified'"),
                new("command_status", "TEXT NOT NULL DEFAULT 'IDLE'"),
                new("physical_status", "TEXT NOT NULL DEFAULT 'UNKNOWN'"),
                new("last_event_at_utc", "TEXT NULL"),
                new("created_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'"),
                new("updated_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("cameras", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("name", "TEXT NOT NULL DEFAULT ''"),
                new("host", "TEXT NOT NULL DEFAULT ''"),
                new("https_port", "INTEGER NOT NULL DEFAULT 443"),
                new("username", "TEXT NOT NULL DEFAULT ''"),
                new("checkpoint_name", "TEXT NOT NULL DEFAULT 'Main Gate'"),
                new("direction_mode", "INTEGER NOT NULL DEFAULT 2"),
                new("entry_direction_tokens", "TEXT NOT NULL DEFAULT 'enter,entry,in,forward,approach,incoming'"),
                new("exit_direction_tokens", "TEXT NOT NULL DEFAULT 'exit,out,reverse,leave,outgoing'"),
                new("pinned_cert_thumbprint", "TEXT NULL"),
                new("model", "TEXT NULL"),
                new("firmware_version", "TEXT NULL"),
                new("serial_number", "TEXT NULL"),
                new("applied_profile_id", "TEXT NULL"),
                new("applied_doc_ref", "TEXT NULL"),
                new("connection_status", "TEXT NOT NULL DEFAULT 'Unverified'"),
                new("last_connected_at_utc", "TEXT NULL"),
                new("last_disconnected_at_utc", "TEXT NULL"),
                new("last_error", "TEXT NULL"),
                new("created_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'"),
                new("updated_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("plates", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("camera_id", "TEXT NOT NULL DEFAULT ''"),
                new("raw_plate", "TEXT NOT NULL DEFAULT ''"),
                new("normalized_plate", "TEXT NOT NULL DEFAULT ''"),
                new("sync_status", "INTEGER NOT NULL DEFAULT 0"),
                new("last_confirmed_at_utc", "TEXT NULL"),
                new("last_sync_attempt_at_utc", "TEXT NULL"),
                new("last_error", "TEXT NULL"),
                new("created_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'"),
                new("updated_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("anpr_passages", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("camera_id", "TEXT NOT NULL DEFAULT ''"),
                new("camera_name", "TEXT NOT NULL DEFAULT ''"),
                new("checkpoint_name", "TEXT NOT NULL DEFAULT 'Main Gate'"),
                new("device_event_id", "TEXT NOT NULL DEFAULT ''"),
                new("raw_plate", "TEXT NOT NULL DEFAULT ''"),
                new("normalized_plate", "TEXT NOT NULL DEFAULT ''"),
                new("captured_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'"),
                new("received_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'"),
                new("raw_direction", "TEXT NOT NULL DEFAULT ''"),
                new("resolved_direction", "INTEGER NOT NULL DEFAULT 2"),
                new("occupancy_delta", "INTEGER NOT NULL DEFAULT 0"),
                new("is_late", "INTEGER NOT NULL DEFAULT 0"),
                new("confidence", "REAL NOT NULL DEFAULT 0"),
                new("notes", "TEXT NULL")
            }),
            ("connection_outages", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("camera_id", "TEXT NOT NULL DEFAULT ''"),
                new("camera_name", "TEXT NOT NULL DEFAULT ''"),
                new("started_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'"),
                new("ended_at_utc", "TEXT NULL"),
                new("reason", "TEXT NOT NULL DEFAULT ''")
            }),
            ("parking_state", new ExpectedColumnSpec[]
            {
                new("id", "INTEGER PRIMARY KEY CHECK(id = 1)"),
                new("current_occupancy", "INTEGER NOT NULL DEFAULT 0"),
                new("updated_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("update_history", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("from_version", "TEXT NOT NULL DEFAULT ''"),
                new("to_version", "TEXT NOT NULL DEFAULT ''"),
                new("status", "TEXT NOT NULL DEFAULT ''"),
                new("details", "TEXT NULL"),
                new("created_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("audit_logs", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("action", "TEXT NOT NULL DEFAULT ''"),
                new("subject", "TEXT NOT NULL DEFAULT ''"),
                new("details", "TEXT NULL"),
                new("created_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("api_clients", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("name", "TEXT NOT NULL DEFAULT ''"),
                new("role", "INTEGER NOT NULL DEFAULT 2"),
                new("key_prefix", "TEXT NOT NULL DEFAULT ''"),
                new("key_hash", "TEXT NOT NULL DEFAULT ''"),
                new("require_hmac", "INTEGER NOT NULL DEFAULT 1"),
                new("rate_limit_per_min", "INTEGER NOT NULL DEFAULT 120"),
                new("allowed_ips", "TEXT NOT NULL DEFAULT '127.0.0.1,::1'"),
                new("active", "INTEGER NOT NULL DEFAULT 1"),
                new("last_used_at_utc", "TEXT NULL"),
                new("last_status_code", "INTEGER NULL"),
                new("created_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("api_nonces", new ExpectedColumnSpec[]
            {
                new("client_id", "TEXT NOT NULL DEFAULT ''"),
                new("nonce", "TEXT NOT NULL DEFAULT ''"),
                new("expires_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("api_request_logs", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("direction", "TEXT NOT NULL DEFAULT 'INBOUND'"),
                new("method", "TEXT NOT NULL DEFAULT 'GET'"),
                new("path", "TEXT NOT NULL DEFAULT '/'"),
                new("client_id", "TEXT NULL"),
                new("status_code", "INTEGER NOT NULL DEFAULT 200"),
                new("ok", "INTEGER NOT NULL DEFAULT 1"),
                new("latency_ms", "INTEGER NOT NULL DEFAULT 0"),
                new("summary", "TEXT NULL"),
                new("error_message", "TEXT NULL"),
                new("created_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("outbound_api_configs", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("name", "TEXT NOT NULL DEFAULT 'External Authorization API'"),
                new("base_url", "TEXT NOT NULL DEFAULT ''"),
                new("sync_path", "TEXT NOT NULL DEFAULT '/api/v1/access/authorized'"),
                new("auth_mode", "INTEGER NOT NULL DEFAULT 2"),
                new("header_name", "TEXT NOT NULL DEFAULT 'X-API-Key'"),
                new("pinned_cert_thumbprint", "TEXT NULL"),
                new("enabled", "INTEGER NOT NULL DEFAULT 0"),
                new("poll_interval_seconds", "INTEGER NOT NULL DEFAULT 30"),
                new("last_sync_at_utc", "TEXT NULL"),
                new("last_status", "TEXT NULL"),
                new("last_error", "TEXT NULL"),
                new("updated_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("access_requests", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("license_plate", "TEXT NOT NULL DEFAULT ''"),
                new("normalized_plate", "TEXT NOT NULL DEFAULT ''"),
                new("checkpoint_name", "TEXT NOT NULL DEFAULT 'Main Gate'"),
                new("door_id", "TEXT NOT NULL DEFAULT ''"),
                new("command", "TEXT NOT NULL DEFAULT 'OPEN'"),
                new("external_user_id", "TEXT NULL"),
                new("source", "TEXT NOT NULL DEFAULT 'API'"),
                new("status", "TEXT NOT NULL DEFAULT 'REQUEST_RECEIVED'"),
                new("requested_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'"),
                new("expires_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:01:00.0000000Z'"),
                new("opened_at_utc", "TEXT NULL"),
                new("closed_at_utc", "TEXT NULL"),
                new("vehicle_count", "INTEGER NOT NULL DEFAULT 0"),
                new("created_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'"),
                new("updated_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("violations", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("request_id", "TEXT NULL"),
                new("passage_id", "TEXT NULL"),
                new("camera_id", "TEXT NULL"),
                new("checkpoint_name", "TEXT NOT NULL DEFAULT 'Main Gate'"),
                new("kind", "TEXT NOT NULL DEFAULT 'UNAUTHORIZED_VEHICLE'"),
                new("severity", "TEXT NOT NULL DEFAULT 'HIGH'"),
                new("review_status", "TEXT NOT NULL DEFAULT 'OPEN'"),
                new("expected_plate", "TEXT NULL"),
                new("actual_plate", "TEXT NULL"),
                new("details", "TEXT NULL"),
                new("admin_comment", "TEXT NULL"),
                new("reviewed_at_utc", "TEXT NULL"),
                new("created_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'"),
                new("updated_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("operators", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("username", "TEXT NOT NULL DEFAULT ''"),
                new("display_name", "TEXT NOT NULL DEFAULT ''"),
                new("role_name", "TEXT NOT NULL DEFAULT 'SecurityOperator'"),
                new("active", "INTEGER NOT NULL DEFAULT 1"),
                new("notes", "TEXT NULL"),
                new("last_login_at_utc", "TEXT NULL"),
                new("created_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'"),
                new("updated_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            }),
            ("door_events", new ExpectedColumnSpec[]
            {
                new("id", "TEXT PRIMARY KEY"),
                new("door_id", "TEXT NOT NULL DEFAULT ''"),
                new("door_name", "TEXT NOT NULL DEFAULT ''"),
                new("checkpoint_name", "TEXT NOT NULL DEFAULT 'Main Gate'"),
                new("command_status", "TEXT NOT NULL DEFAULT 'IDLE'"),
                new("physical_status", "TEXT NOT NULL DEFAULT 'UNKNOWN'"),
                new("request_id", "TEXT NULL"),
                new("details", "TEXT NULL"),
                new("recorded_at_utc", "TEXT NOT NULL DEFAULT '2026-01-01T00:00:00.0000000Z'")
            })
        };

        public DatabaseBootstrapReport VerifyAndRepairDatabase(bool createdNew = false, bool recoveredCorrupt = false, string? quarantinedPath = null)
        {
            var report = new DatabaseBootstrapReport
            {
                CreatedNewDatabase = createdNew,
                RecoveredFromCorruption = recoveredCorrupt,
                QuarantinedCorruptPath = quarantinedPath
            };

            DateTime now = DateTime.UtcNow;

            Database.RunInTransaction(db =>
            {
                var beforeTables = new HashSet<string>(
                    db.Query("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';").Select(r => r.GetString("name")),
                    StringComparer.OrdinalIgnoreCase);

                var beforeColsByTable = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (string tbl in beforeTables)
                {
                    beforeColsByTable[tbl] = new HashSet<string>(
                        db.Query($"PRAGMA table_info(\"{tbl}\");").Select(r => r.GetString("name")),
                        StringComparer.OrdinalIgnoreCase);
                }

                bool hadParkingStateRow = beforeTables.Contains("parking_state")
                    && db.QueryScalar<int>("SELECT COUNT(*) FROM parking_state WHERE id=1;") > 0;

                // 1. Re-apply idempotent DDL from all built-in migrations so dropped tables/indexes are recreated.
                db.Exec(@"
CREATE TABLE IF NOT EXISTS schema_migrations (
    version INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    applied_at_utc TEXT NOT NULL
);");
                foreach (var step in DefaultMigrations.OrderBy(m => m.Version))
                {
                    step.Apply(db);
                    db.Execute(
                        "INSERT OR IGNORE INTO schema_migrations(version, name, applied_at_utc) VALUES (?1, ?2, ?3);",
                        step.Version, step.Name, now);
                }

                // 2. Verify every table & column across the full catalog and add any missing columns.
                foreach (var spec in ExpectedSchemaSpecs)
                {
                    bool existedBefore = beforeTables.Contains(spec.Table);
                    if (!existedBefore)
                    {
                        report.CreatedTables.Add(spec.Table);
                    }

                    var existingCols = new HashSet<string>(
                        db.Query($"PRAGMA table_info(\"{spec.Table}\");").Select(r => r.GetString("name")),
                        StringComparer.OrdinalIgnoreCase);

                    beforeColsByTable.TryGetValue(spec.Table, out var preCols);

                    foreach (var col in spec.Columns)
                    {
                        if (!existingCols.Contains(col.Name))
                        {
                            db.Exec($"ALTER TABLE \"{spec.Table}\" ADD COLUMN \"{col.Name}\" {col.Definition};");
                            report.AddedColumns.Add($"{spec.Table}.{col.Name}");
                        }
                        else if (existedBefore && preCols != null && !preCols.Contains(col.Name))
                        {
                            report.AddedColumns.Add($"{spec.Table}.{col.Name}");
                        }
                    }
                }

                // 3. Re-ensure unique/secondary indexes that might have been dropped manually.
                db.Exec(@"
CREATE UNIQUE INDEX IF NOT EXISTS idx_operators_username ON operators(username);
CREATE UNIQUE INDEX IF NOT EXISTS idx_plates_cam_norm ON plates(camera_id, normalized_plate);
CREATE UNIQUE INDEX IF NOT EXISTS idx_passages_cam_evt ON anpr_passages(camera_id, device_event_id);
CREATE INDEX IF NOT EXISTS idx_passages_captured ON anpr_passages(captured_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_passages_plate ON anpr_passages(normalized_plate, captured_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_passages_cam_dir ON anpr_passages(camera_id, resolved_direction);
CREATE INDEX IF NOT EXISTS idx_outages_cam ON connection_outages(camera_id, started_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_api_nonces_exp ON api_nonces(expires_at_utc);
CREATE INDEX IF NOT EXISTS idx_api_logs_time ON api_request_logs(created_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_requests_status ON access_requests(status, expires_at_utc);
CREATE INDEX IF NOT EXISTS idx_requests_checkpoint ON access_requests(checkpoint_name, requested_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_violations_status ON violations(review_status, created_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_door_events_time ON door_events(door_id, recorded_at_utc DESC);
");

                // 4. Fill missing baseline / default data rows without overwriting user values.
                if (!hadParkingStateRow)
                {
                    int computedOccupancy = Math.Max(0, db.QueryScalar<int>("SELECT COALESCE(SUM(occupancy_delta), 0) FROM anpr_passages;"));
                    db.Execute(
                        @"INSERT INTO parking_state(id, current_occupancy, updated_at_utc) VALUES (1, ?1, ?2)
                          ON CONFLICT(id) DO UPDATE SET current_occupancy=excluded.current_occupancy, updated_at_utc=excluded.updated_at_utc;",
                        computedOccupancy, now);
                    report.FilledDefaults.Add($"parking_state(id=1,occupancy={computedOccupancy})");
                }

                (string Key, string DefaultVal)[] defaultSettings =
                {
                    ("site_name", string.Empty),
                    ("lang", "1"),
                    ("dark", "False"),
                    ("dedup_window_seconds", "5"),
                    ("late_grace_seconds", "15"),
                    ("update_mode", ((int)AutoUpdateMode.AutoDownloadAndUpdate).ToString()),
                    ("update_interval_minutes", "30")
                };
                foreach (var (k, v) in defaultSettings)
                {
                    int inserted = db.Execute(
                        "INSERT OR IGNORE INTO app_settings(key, value, updated_at_utc) VALUES (?1, ?2, ?3);",
                        k, v, now);
                    if (inserted > 0)
                    {
                        report.FilledDefaults.Add($"app_settings.{k}");
                    }
                }

                int insertedOutbound = db.Execute(
                    @"INSERT OR IGNORE INTO outbound_api_configs(
                        id, name, base_url, sync_path, auth_mode, header_name, enabled, poll_interval_seconds, updated_at_utc)
                      VALUES ('primary-auth', 'External Authorization API', '', '/api/v1/access/authorized', 2, 'X-API-Key', 0, 30, ?1);",
                    now);
                if (insertedOutbound > 0)
                {
                    report.FilledDefaults.Add("outbound_api_configs.primary-auth");
                }

                int activeAdmins = db.QueryScalar<int>(
                    "SELECT COUNT(*) FROM operators WHERE active=1 AND role_name='Administrator';");
                if (activeAdmins == 0)
                {
                    var anyOp = db.Query("SELECT id, username FROM operators ORDER BY created_at_utc ASC LIMIT 1;");
                    if (anyOp.Count > 0)
                    {
                        db.Execute("UPDATE operators SET active=1, role_name='Administrator', updated_at_utc=?1 WHERE id=?2;",
                            now, anyOp[0].GetString("id"));
                        report.FilledDefaults.Add($"operators.promoted({anyOp[0].GetString("username")})");
                    }
                    else
                    {
                        string currentUser = string.IsNullOrWhiteSpace(Environment.UserName) ? "operator" : Environment.UserName.Trim();
                        db.Execute(
                            @"INSERT OR IGNORE INTO operators(
                                id, username, display_name, role_name, active, notes, last_login_at_utc, created_at_utc, updated_at_utc)
                              VALUES (?1, ?2, ?3, 'Administrator', 1, 'Auto-provisioned local administrator', ?4, ?4, ?4);",
                            Guid.NewGuid().ToString("N"), currentUser, currentUser, now);
                        report.FilledDefaults.Add($"operators.admin({currentUser})");
                    }
                }

                // 5. Normalize / backfill partial rows (empty checkpoint names, command/physical states, normalized plates).
                int fixedDoors = 0;
                fixedDoors += db.Execute("UPDATE doors SET checkpoint_name=name WHERE checkpoint_name IS NULL OR TRIM(checkpoint_name)='';");
                fixedDoors += db.Execute("UPDATE doors SET command_status='IDLE' WHERE command_status IS NULL OR TRIM(command_status)='';");
                fixedDoors += db.Execute("UPDATE doors SET physical_status='UNKNOWN' WHERE physical_status IS NULL OR TRIM(physical_status)='';");
                fixedDoors += db.Execute("UPDATE doors SET status='Unverified' WHERE status IS NULL OR TRIM(status)='';");

                int fixedCameras = 0;
                fixedCameras += db.Execute("UPDATE cameras SET checkpoint_name=name WHERE checkpoint_name IS NULL OR TRIM(checkpoint_name)='';");
                fixedCameras += db.Execute("UPDATE cameras SET entry_direction_tokens='enter,entry,in,forward,approach,incoming' WHERE entry_direction_tokens IS NULL OR TRIM(entry_direction_tokens)='';");
                fixedCameras += db.Execute("UPDATE cameras SET exit_direction_tokens='exit,out,reverse,leave,outgoing' WHERE exit_direction_tokens IS NULL OR TRIM(exit_direction_tokens)='';");
                fixedCameras += db.Execute("UPDATE cameras SET connection_status='Unverified' WHERE connection_status IS NULL OR TRIM(connection_status)='';");

                int fixedPlates = 0;
                foreach (var pr in db.Query("SELECT id, raw_plate FROM plates WHERE normalized_plate IS NULL OR TRIM(normalized_plate)='';"))
                {
                    if (PlateNormalizer.TryNormalize(pr.GetString("raw_plate"), out string norm, out _))
                    {
                        fixedPlates += db.Execute(
                            "UPDATE plates SET normalized_plate=?1, updated_at_utc=?2 WHERE id=?3;",
                            norm, now, pr.GetString("id"));
                    }
                }

                report.RowsRepaired = fixedDoors + fixedCameras + fixedPlates;
                report.VerifiedTablesCount = ExpectedSchemaSpecs.Length;
            });

            report.IntegrityOk = CheckIntegrity();
            LastBootstrapReport = report;

            if (report.RecoveredFromCorruption)
            {
                AddAuditLog("DB_RECOVERED_CORRUPT", System.IO.Path.GetFileName(DatabasePath), report.Summary);
            }
            else if (report.CreatedNewDatabase)
            {
                AddAuditLog("DB_AUTO_CREATED", System.IO.Path.GetFileName(DatabasePath), report.Summary);
            }
            else if (report.HasRepairs)
            {
                AddAuditLog("DB_REPAIRED_MISSING_PARTS", System.IO.Path.GetFileName(DatabasePath), report.Summary);
            }

            return report;
        }
    }
}
