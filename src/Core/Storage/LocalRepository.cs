using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using SmartVehicleAccess.Core.Models;

namespace SmartVehicleAccess.Core.Storage
{
    public interface IMigrationStep
    {
        int Version { get; }
        string Name { get; }
        void Apply(SqliteDatabase db);
    }

    public sealed class InitialSchemaMigration : IMigrationStep
    {
        public int Version => 1;
        public string Name => "InitialSchema";

        public void Apply(SqliteDatabase db)
        {
            db.Exec(@"
CREATE TABLE IF NOT EXISTS app_settings (
    key TEXT PRIMARY KEY,
    value TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS doors (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    host TEXT NOT NULL,
    checkpoint_name TEXT NOT NULL,
    status TEXT NOT NULL,
    created_at_utc TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS cameras (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    host TEXT NOT NULL,
    https_port INTEGER NOT NULL DEFAULT 443,
    username TEXT NOT NULL,
    checkpoint_name TEXT NOT NULL,
    direction_mode INTEGER NOT NULL DEFAULT 2,
    entry_direction_tokens TEXT NOT NULL,
    exit_direction_tokens TEXT NOT NULL,
    pinned_cert_thumbprint TEXT NULL,
    model TEXT NULL,
    firmware_version TEXT NULL,
    serial_number TEXT NULL,
    applied_profile_id TEXT NULL,
    applied_doc_ref TEXT NULL,
    connection_status TEXT NOT NULL DEFAULT 'Unverified',
    last_connected_at_utc TEXT NULL,
    last_disconnected_at_utc TEXT NULL,
    last_error TEXT NULL,
    created_at_utc TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS plates (
    id TEXT PRIMARY KEY,
    camera_id TEXT NOT NULL,
    raw_plate TEXT NOT NULL,
    normalized_plate TEXT NOT NULL,
    sync_status INTEGER NOT NULL DEFAULT 0,
    last_confirmed_at_utc TEXT NULL,
    last_sync_attempt_at_utc TEXT NULL,
    last_error TEXT NULL,
    created_at_utc TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL,
    UNIQUE(camera_id, normalized_plate),
    FOREIGN KEY(camera_id) REFERENCES cameras(id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS anpr_passages (
    id TEXT PRIMARY KEY,
    camera_id TEXT NOT NULL,
    camera_name TEXT NOT NULL,
    checkpoint_name TEXT NOT NULL,
    device_event_id TEXT NOT NULL,
    raw_plate TEXT NOT NULL,
    normalized_plate TEXT NOT NULL,
    captured_at_utc TEXT NOT NULL,
    received_at_utc TEXT NOT NULL,
    raw_direction TEXT NOT NULL,
    resolved_direction INTEGER NOT NULL,
    occupancy_delta INTEGER NOT NULL,
    is_late INTEGER NOT NULL DEFAULT 0,
    confidence REAL NOT NULL DEFAULT 0,
    notes TEXT NULL,
    UNIQUE(camera_id, device_event_id)
);

CREATE INDEX IF NOT EXISTS idx_passages_captured ON anpr_passages(captured_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_passages_plate ON anpr_passages(normalized_plate, captured_at_utc DESC);
CREATE INDEX IF NOT EXISTS idx_passages_cam_dir ON anpr_passages(camera_id, resolved_direction);

CREATE TABLE IF NOT EXISTS connection_outages (
    id TEXT PRIMARY KEY,
    camera_id TEXT NOT NULL,
    camera_name TEXT NOT NULL,
    started_at_utc TEXT NOT NULL,
    ended_at_utc TEXT NULL,
    reason TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_outages_cam ON connection_outages(camera_id, started_at_utc DESC);

CREATE TABLE IF NOT EXISTS parking_state (
    id INTEGER PRIMARY KEY CHECK(id = 1),
    current_occupancy INTEGER NOT NULL DEFAULT 0,
    updated_at_utc TEXT NOT NULL
);

INSERT OR IGNORE INTO parking_state(id, current_occupancy, updated_at_utc) VALUES (1, 0, '2026-01-01T00:00:00.0000000Z');

CREATE TABLE IF NOT EXISTS update_history (
    id TEXT PRIMARY KEY,
    from_version TEXT NOT NULL,
    to_version TEXT NOT NULL,
    status TEXT NOT NULL,
    details TEXT NULL,
    created_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS audit_logs (
    id TEXT PRIMARY KEY,
    action TEXT NOT NULL,
    subject TEXT NOT NULL,
    details TEXT NULL,
    created_at_utc TEXT NOT NULL
);
");
        }
    }

    public sealed partial class LocalRepository : IDisposable
    {
        public string DataDirectory { get; }
        public string DatabasePath { get; }
        public string LegacyXmlPath { get; }
        public string BackupsDirectory { get; }
        public SqliteDatabase Database { get; private set; }
        public DatabaseBootstrapReport LastBootstrapReport { get; private set; } = new DatabaseBootstrapReport();

        public LocalRepository(string? dataDirectory = null, IEnumerable<IMigrationStep>? extraMigrations = null)
        {
            DataDirectory = dataDirectory
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Smart Vehicle Access");
            DatabasePath = Path.Combine(DataDirectory, "access.db");
            LegacyXmlPath = Path.Combine(DataDirectory, "desktop.xml");
            BackupsDirectory = Path.Combine(DataDirectory, "backups");

            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(BackupsDirectory);

            bool existedBefore = File.Exists(DatabasePath) && new FileInfo(DatabasePath).Length > 0;
            bool recoveredCorrupt = false;
            string? quarantinedPath = null;

            try
            {
                Database = new SqliteDatabase(DatabasePath);
                if (existedBefore && !CheckIntegrity())
                {
                    throw new InvalidOperationException("SQLite integrity check failed.");
                }
            }
            catch
            {
                Database?.Dispose();
                if (File.Exists(DatabasePath))
                {
                    string qDir = Path.Combine(BackupsDirectory, $"corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}");
                    Directory.CreateDirectory(qDir);
                    quarantinedPath = Path.Combine(qDir, "access.db");
                    File.Move(DatabasePath, quarantinedPath, overwrite: true);
                    foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
                    {
                        string sidecar = DatabasePath + suffix;
                        if (File.Exists(sidecar)) File.Move(sidecar, quarantinedPath + suffix, overwrite: true);
                    }
                    recoveredCorrupt = true;
                    existedBefore = false;
                }
                Database = new SqliteDatabase(DatabasePath);
            }

            LastBootstrapReport = VerifyAndRepairDatabase(
                createdNew: !existedBefore && !recoveredCorrupt,
                recoveredCorrupt: recoveredCorrupt,
                quarantinedPath: quarantinedPath);
            RunExtraMigrations(extraMigrations);
            ImportLegacyDesktopXmlIfNeeded();
        }

        public static IReadOnlyList<IMigrationStep> DefaultMigrations { get; } = new IMigrationStep[]
        {
            new InitialSchemaMigration(),
            new ApiAndCorrelationSchemaMigration(),
            new OperatorUsersAndDoorsSchemaMigration()
        };

        private void RunExtraMigrations(IEnumerable<IMigrationStep>? extraMigrations)
        {
            if (extraMigrations is null) return;
            var applied = new HashSet<int>(
                Database.Query("SELECT version FROM schema_migrations").Select(r => r.GetInt("version")));

            foreach (var step in extraMigrations.OrderBy(m => m.Version))
            {
                if (applied.Contains(step.Version)) continue;
                Database.RunInTransaction(db =>
                {
                    step.Apply(db);
                    db.Execute(
                        "INSERT INTO schema_migrations(version, name, applied_at_utc) VALUES (?1, ?2, ?3);",
                        step.Version, step.Name, DateTime.UtcNow);
                });
            }
        }

        public bool CheckIntegrity()
        {
            var rows = Database.Query("PRAGMA integrity_check;");
            return rows.Count > 0 && string.Equals(rows[0].GetString("integrity_check"), "ok", StringComparison.OrdinalIgnoreCase);
        }

        public string CreateBackupSnapshot(string prefix = "manual")
        {
            Directory.CreateDirectory(BackupsDirectory);
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            string file = Path.Combine(BackupsDirectory, $"{prefix}-{stamp}-{Guid.NewGuid().ToString("N")[..6]}.db");
            Database.CreateBackup(file);
            AddAuditLog("BACKUP_CREATED", Path.GetFileName(file), $"Path={file}");
            return file;
        }

        public AppSettingsRecord GetSettings()
        {
            var rows = Database.Query("SELECT key, value FROM app_settings;");
            var map = rows.ToDictionary(r => r.GetString("key"), r => r.GetString("value"), StringComparer.OrdinalIgnoreCase);

            return new AppSettingsRecord
            {
                SiteName = map.TryGetValue("site_name", out var s) ? s : string.Empty,
                Language = map.TryGetValue("lang", out var l) && int.TryParse(l, out int li) && li >= 1 && li <= 3 ? li : 1,
                DarkTheme = map.TryGetValue("dark", out var d) && bool.TryParse(d, out bool dbVal) && dbVal,
                DedupWindowSeconds = map.TryGetValue("dedup_window_seconds", out var dw) && int.TryParse(dw, out int dwi) ? Math.Clamp(dwi, 0, 300) : 5,
                LateArrivalGraceSeconds = map.TryGetValue("late_grace_seconds", out var lg) && int.TryParse(lg, out int lgi) ? Math.Clamp(lgi, 0, 3600) : 15,
                UpdateMode = map.TryGetValue("update_mode", out var um) && int.TryParse(um, out int umi) && umi >= 0 && umi <= 2
                    ? (AutoUpdateMode)umi
                    : AutoUpdateMode.AutoDownloadAndUpdate,
                UpdateCheckIntervalMinutes = map.TryGetValue("update_interval_minutes", out var ui) && int.TryParse(ui, out int uii)
                    ? Math.Clamp(uii, 5, 1440)
                    : 30
            };
        }

        public void SaveSettings(AppSettingsRecord settings)
        {
            DateTime now = DateTime.UtcNow;
            Database.RunInTransaction(db =>
            {
                UpsertSetting(db, "site_name", settings.SiteName ?? string.Empty, now);
                UpsertSetting(db, "lang", Math.Clamp(settings.Language, 1, 3).ToString(), now);
                UpsertSetting(db, "dark", settings.DarkTheme.ToString(), now);
                UpsertSetting(db, "dedup_window_seconds", Math.Clamp(settings.DedupWindowSeconds, 0, 300).ToString(), now);
                UpsertSetting(db, "late_grace_seconds", Math.Clamp(settings.LateArrivalGraceSeconds, 0, 3600).ToString(), now);
                UpsertSetting(db, "update_mode", ((int)settings.UpdateMode).ToString(), now);
                UpsertSetting(db, "update_interval_minutes", Math.Clamp(settings.UpdateCheckIntervalMinutes, 5, 1440).ToString(), now);
            });
        }

        private static void UpsertSetting(SqliteDatabase db, string key, string value, DateTime now)
        {
            db.Execute(
                @"INSERT INTO app_settings(key, value, updated_at_utc) VALUES (?1, ?2, ?3)
                  ON CONFLICT(key) DO UPDATE SET value=excluded.value, updated_at_utc=excluded.updated_at_utc;",
                key, value, now);
        }

        public List<DoorConfig> GetDoors()
        {
            return Database.Query("SELECT * FROM doors ORDER BY name ASC;").Select(r => new DoorConfig
            {
                Id = r.GetString("id"),
                Name = r.GetString("name"),
                Host = r.GetString("host"),
                CheckpointName = r.GetString("checkpoint_name"),
                Status = r.GetString("status"),
                CommandStatus = r.GetString("command_status", "IDLE"),
                PhysicalStatus = r.GetString("physical_status", "UNKNOWN"),
                LastEventAtUtc = r.GetNullableDateTimeUtc("last_event_at_utc"),
                CreatedAtUtc = r.GetDateTimeUtc("created_at_utc"),
                UpdatedAtUtc = r.GetDateTimeUtc("updated_at_utc")
            }).ToList();
        }

        public void UpsertDoor(DoorConfig door)
        {
            DateTime now = DateTime.UtcNow;
            if (string.IsNullOrWhiteSpace(door.Id)) door.Id = Guid.NewGuid().ToString("N");
            door.UpdatedAtUtc = now;
            Database.Execute(
                @"INSERT INTO doors(
                    id, name, host, checkpoint_name, status, command_status, physical_status, last_event_at_utc, created_at_utc, updated_at_utc)
                  VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10)
                  ON CONFLICT(id) DO UPDATE SET
                    name=excluded.name, host=excluded.host, checkpoint_name=excluded.checkpoint_name,
                    status=excluded.status, command_status=excluded.command_status,
                    physical_status=excluded.physical_status, last_event_at_utc=excluded.last_event_at_utc,
                    updated_at_utc=excluded.updated_at_utc;",
                door.Id, door.Name, door.Host, door.CheckpointName, door.Status,
                string.IsNullOrWhiteSpace(door.CommandStatus) ? "IDLE" : door.CommandStatus,
                string.IsNullOrWhiteSpace(door.PhysicalStatus) ? "UNKNOWN" : door.PhysicalStatus,
                door.LastEventAtUtc, door.CreatedAtUtc, now);
        }

        public void DeleteDoor(string doorId)
        {
            Database.Execute("DELETE FROM doors WHERE id=?1;", doorId);
        }

        public List<CameraConfig> GetCameras()
        {
            return Database.Query("SELECT * FROM cameras ORDER BY name ASC;").Select(MapCamera).ToList();
        }

        public CameraConfig? GetCamera(string cameraId)
        {
            var rows = Database.Query("SELECT * FROM cameras WHERE id=?1 LIMIT 1;", cameraId);
            return rows.Count == 0 ? null : MapCamera(rows[0]);
        }

        public void UpsertCamera(CameraConfig cam)
        {
            DateTime now = DateTime.UtcNow;
            if (string.IsNullOrWhiteSpace(cam.Id)) cam.Id = Guid.NewGuid().ToString("N");
            cam.UpdatedAtUtc = now;

            Database.Execute(
                @"INSERT INTO cameras(
                    id, name, host, https_port, username, checkpoint_name, direction_mode,
                    entry_direction_tokens, exit_direction_tokens, pinned_cert_thumbprint,
                    model, firmware_version, serial_number, applied_profile_id, applied_doc_ref,
                    connection_status, last_connected_at_utc, last_disconnected_at_utc, last_error,
                    created_at_utc, updated_at_utc)
                  VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12, ?13, ?14, ?15, ?16, ?17, ?18, ?19, ?20, ?21)
                  ON CONFLICT(id) DO UPDATE SET
                    name=excluded.name, host=excluded.host, https_port=excluded.https_port,
                    username=excluded.username, checkpoint_name=excluded.checkpoint_name,
                    direction_mode=excluded.direction_mode,
                    entry_direction_tokens=excluded.entry_direction_tokens,
                    exit_direction_tokens=excluded.exit_direction_tokens,
                    pinned_cert_thumbprint=excluded.pinned_cert_thumbprint,
                    model=excluded.model, firmware_version=excluded.firmware_version,
                    serial_number=excluded.serial_number, applied_profile_id=excluded.applied_profile_id,
                    applied_doc_ref=excluded.applied_doc_ref, connection_status=excluded.connection_status,
                    last_connected_at_utc=excluded.last_connected_at_utc,
                    last_disconnected_at_utc=excluded.last_disconnected_at_utc,
                    last_error=excluded.last_error, updated_at_utc=excluded.updated_at_utc;",
                cam.Id, cam.Name, cam.Host, cam.HttpsPort, cam.Username, cam.CheckpointName,
                (int)cam.DirectionMode, cam.EntryDirectionTokens, cam.ExitDirectionTokens,
                cam.PinnedCertThumbprint, cam.Model, cam.FirmwareVersion, cam.SerialNumber,
                cam.AppliedProfileId, cam.AppliedDocRef, cam.ConnectionStatus,
                cam.LastConnectedAtUtc, cam.LastDisconnectedAtUtc, cam.LastError,
                cam.CreatedAtUtc, now);
        }

        public void DeleteCamera(string cameraId)
        {
            Database.Execute("DELETE FROM cameras WHERE id=?1;", cameraId);
        }

        private static CameraConfig MapCamera(SqliteRow r)
        {
            return new CameraConfig
            {
                Id = r.GetString("id"),
                Name = r.GetString("name"),
                Host = r.GetString("host"),
                HttpsPort = r.GetInt("https_port", 443),
                Username = r.GetString("username"),
                CheckpointName = r.GetString("checkpoint_name"),
                DirectionMode = (CameraDirectionMode)r.GetInt("direction_mode", 2),
                EntryDirectionTokens = r.GetString("entry_direction_tokens", "enter,entry,in,forward,approach,incoming"),
                ExitDirectionTokens = r.GetString("exit_direction_tokens", "exit,out,reverse,leave,outgoing"),
                PinnedCertThumbprint = r.GetNullableString("pinned_cert_thumbprint"),
                Model = r.GetNullableString("model"),
                FirmwareVersion = r.GetNullableString("firmware_version"),
                SerialNumber = r.GetNullableString("serial_number"),
                AppliedProfileId = r.GetNullableString("applied_profile_id"),
                AppliedDocRef = r.GetNullableString("applied_doc_ref"),
                ConnectionStatus = r.GetString("connection_status", "Unverified"),
                LastConnectedAtUtc = r.GetNullableDateTimeUtc("last_connected_at_utc"),
                LastDisconnectedAtUtc = r.GetNullableDateTimeUtc("last_disconnected_at_utc"),
                LastError = r.GetNullableString("last_error"),
                CreatedAtUtc = r.GetDateTimeUtc("created_at_utc"),
                UpdatedAtUtc = r.GetDateTimeUtc("updated_at_utc")
            };
        }

        public List<PlateRecord> GetPlates(string? cameraId = null)
        {
            var rows = string.IsNullOrWhiteSpace(cameraId)
                ? Database.Query("SELECT * FROM plates ORDER BY updated_at_utc DESC;")
                : Database.Query("SELECT * FROM plates WHERE camera_id=?1 ORDER BY updated_at_utc DESC;", cameraId);
            return rows.Select(MapPlate).ToList();
        }

        public PlateRecord? GetPlate(string cameraId, string normalizedPlate)
        {
            var rows = Database.Query(
                "SELECT * FROM plates WHERE camera_id=?1 AND normalized_plate=?2 LIMIT 1;",
                cameraId, normalizedPlate);
            return rows.Count == 0 ? null : MapPlate(rows[0]);
        }

        public void UpsertPlate(PlateRecord plate)
        {
            DateTime now = DateTime.UtcNow;
            if (string.IsNullOrWhiteSpace(plate.Id)) plate.Id = Guid.NewGuid().ToString("N");
            plate.UpdatedAtUtc = now;

            Database.Execute(
                @"INSERT INTO plates(
                    id, camera_id, raw_plate, normalized_plate, sync_status,
                    last_confirmed_at_utc, last_sync_attempt_at_utc, last_error,
                    created_at_utc, updated_at_utc)
                  VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10)
                  ON CONFLICT(camera_id, normalized_plate) DO UPDATE SET
                    raw_plate=excluded.raw_plate, sync_status=excluded.sync_status,
                    last_confirmed_at_utc=excluded.last_confirmed_at_utc,
                    last_sync_attempt_at_utc=excluded.last_sync_attempt_at_utc,
                    last_error=excluded.last_error, updated_at_utc=excluded.updated_at_utc;",
                plate.Id, plate.CameraId, plate.RawPlate, plate.NormalizedPlate, (int)plate.SyncStatus,
                plate.LastConfirmedAtUtc, plate.LastSyncAttemptAtUtc, plate.LastError,
                plate.CreatedAtUtc, now);
        }

        private static PlateRecord MapPlate(SqliteRow r)
        {
            return new PlateRecord
            {
                Id = r.GetString("id"),
                CameraId = r.GetString("camera_id"),
                RawPlate = r.GetString("raw_plate"),
                NormalizedPlate = r.GetString("normalized_plate"),
                SyncStatus = (PlateSyncStatus)r.GetInt("sync_status", 0),
                LastConfirmedAtUtc = r.GetNullableDateTimeUtc("last_confirmed_at_utc"),
                LastSyncAttemptAtUtc = r.GetNullableDateTimeUtc("last_sync_attempt_at_utc"),
                LastError = r.GetNullableString("last_error"),
                CreatedAtUtc = r.GetDateTimeUtc("created_at_utc"),
                UpdatedAtUtc = r.GetDateTimeUtc("updated_at_utc")
            };
        }

        public List<PassageRecord> GetPassages(
            string? plateFilter = null,
            DateTime? fromUtc = null,
            DateTime? toUtc = null,
            string? cameraId = null,
            TrafficDirection? direction = null,
            int limit = 300)
        {
            var conditions = new List<string>();
            var args = new List<object?>();
            int idx = 1;

            if (!string.IsNullOrWhiteSpace(plateFilter))
            {
                string norm = plateFilter.Trim().ToUpperInvariant().Replace(" ", "").Replace("-", "");
                conditions.Add($"(normalized_plate LIKE ?{idx} OR raw_plate LIKE ?{idx + 1})");
                args.Add($"%{norm}%");
                args.Add($"%{plateFilter.Trim()}%");
                idx += 2;
            }
            if (fromUtc.HasValue)
            {
                conditions.Add($"captured_at_utc >= ?{idx}");
                args.Add(fromUtc.Value);
                idx++;
            }
            if (toUtc.HasValue)
            {
                conditions.Add($"captured_at_utc <= ?{idx}");
                args.Add(toUtc.Value);
                idx++;
            }
            if (!string.IsNullOrWhiteSpace(cameraId) && cameraId != "ALL")
            {
                conditions.Add($"camera_id = ?{idx}");
                args.Add(cameraId);
                idx++;
            }
            if (direction.HasValue)
            {
                conditions.Add($"resolved_direction = ?{idx}");
                args.Add((int)direction.Value);
                idx++;
            }

            string where = conditions.Count > 0 ? "WHERE " + string.Join(" AND ", conditions) : string.Empty;
            string sql = $"SELECT * FROM anpr_passages {where} ORDER BY captured_at_utc DESC, received_at_utc DESC LIMIT ?{idx};";
            args.Add(Math.Clamp(limit, 1, 2000));

            return Database.Query(sql, args.ToArray()).Select(MapPassage).ToList();
        }

        private static PassageRecord MapPassage(SqliteRow r)
        {
            return new PassageRecord
            {
                Id = r.GetString("id"),
                CameraId = r.GetString("camera_id"),
                CameraName = r.GetString("camera_name"),
                CheckpointName = r.GetString("checkpoint_name"),
                DeviceEventId = r.GetString("device_event_id"),
                RawPlate = r.GetString("raw_plate"),
                NormalizedPlate = r.GetString("normalized_plate"),
                CapturedAtUtc = r.GetDateTimeUtc("captured_at_utc"),
                ReceivedAtUtc = r.GetDateTimeUtc("received_at_utc"),
                RawDirection = r.GetString("raw_direction"),
                ResolvedDirection = (TrafficDirection)r.GetInt("resolved_direction", 2),
                OccupancyDelta = r.GetInt("occupancy_delta", 0),
                IsLate = r.GetBool("is_late"),
                Confidence = r.GetDouble("confidence"),
                Notes = r.GetNullableString("notes")
            };
        }

        public string StartOutage(string cameraId, string cameraName, string reason)
        {
            var open = Database.Query(
                "SELECT id FROM connection_outages WHERE camera_id=?1 AND ended_at_utc IS NULL LIMIT 1;",
                cameraId);
            if (open.Count > 0) return open[0].GetString("id");

            string id = Guid.NewGuid().ToString("N");
            Database.Execute(
                "INSERT INTO connection_outages(id, camera_id, camera_name, started_at_utc, ended_at_utc, reason) VALUES (?1, ?2, ?3, ?4, NULL, ?5);",
                id, cameraId, cameraName, DateTime.UtcNow, reason);
            return id;
        }

        public void EndOpenOutages(string cameraId)
        {
            Database.Execute(
                "UPDATE connection_outages SET ended_at_utc=?1 WHERE camera_id=?2 AND ended_at_utc IS NULL;",
                DateTime.UtcNow, cameraId);
        }

        public List<ConnectionOutageRecord> GetOutages(string? cameraId = null, int limit = 100)
        {
            var rows = string.IsNullOrWhiteSpace(cameraId) || cameraId == "ALL"
                ? Database.Query("SELECT * FROM connection_outages ORDER BY started_at_utc DESC LIMIT ?1;", limit)
                : Database.Query("SELECT * FROM connection_outages WHERE camera_id=?1 ORDER BY started_at_utc DESC LIMIT ?2;", cameraId, limit);

            return rows.Select(r => new ConnectionOutageRecord
            {
                Id = r.GetString("id"),
                CameraId = r.GetString("camera_id"),
                CameraName = r.GetString("camera_name"),
                StartedAtUtc = r.GetDateTimeUtc("started_at_utc"),
                EndedAtUtc = r.GetNullableDateTimeUtc("ended_at_utc"),
                Reason = r.GetString("reason")
            }).ToList();
        }

        public ParkingSummary GetParkingSummary()
        {
            DateTime todayUtc = DateTime.UtcNow.Date;
            int occupancy = Database.QueryScalar<int>("SELECT current_occupancy FROM parking_state WHERE id=1;");
            int entriesToday = Database.QueryScalar<int>(
                "SELECT COUNT(*) FROM anpr_passages WHERE resolved_direction=0 AND captured_at_utc >= ?1;", todayUtc);
            int exitsToday = Database.QueryScalar<int>(
                "SELECT COUNT(*) FROM anpr_passages WHERE resolved_direction=1 AND captured_at_utc >= ?1;", todayUtc);
            int uncertainToday = Database.QueryScalar<int>(
                "SELECT COUNT(*) FROM anpr_passages WHERE resolved_direction=2 AND captured_at_utc >= ?1;", todayUtc);
            int totalPassages = Database.QueryScalar<int>("SELECT COUNT(*) FROM anpr_passages;");
            int connectedCams = Database.QueryScalar<int>("SELECT COUNT(*) FROM cameras WHERE connection_status='Connected';");
            int totalCams = Database.QueryScalar<int>("SELECT COUNT(*) FROM cameras;");
            int totalDoors = Database.QueryScalar<int>("SELECT COUNT(*) FROM doors;");
            int activeOutages = Database.QueryScalar<int>("SELECT COUNT(*) FROM connection_outages WHERE ended_at_utc IS NULL;");
            int activeReqs = Database.QueryScalar<int>(
                "SELECT COUNT(*) FROM access_requests WHERE status IN ('REQUEST_RECEIVED', 'COMMAND_SENT', 'DOOR_OPENED');");
            int openViolations = Database.QueryScalar<int>(
                "SELECT COUNT(*) FROM violations WHERE review_status IN ('OPEN', 'IN_REVIEW');");
            int activeClients = Database.QueryScalar<int>(
                "SELECT COUNT(*) FROM api_clients WHERE active=1;");

            return new ParkingSummary
            {
                CurrentOccupancy = Math.Max(0, occupancy),
                EntriesToday = entriesToday,
                ExitsToday = exitsToday,
                UncertainToday = uncertainToday,
                TotalPassages = totalPassages,
                ConnectedCameras = connectedCams,
                TotalCameras = totalCams,
                TotalDoors = totalDoors,
                ActiveOutages = activeOutages,
                ActiveAccessRequests = activeReqs,
                OpenViolations = openViolations,
                ActiveApiClients = activeClients
            };
        }

        public void AddUpdateHistory(string fromVersion, string toVersion, string status, string? details)
        {
            Database.Execute(
                "INSERT INTO update_history(id, from_version, to_version, status, details, created_at_utc) VALUES (?1, ?2, ?3, ?4, ?5, ?6);",
                Guid.NewGuid().ToString("N"), fromVersion, toVersion, status, details, DateTime.UtcNow);
        }

        public List<UpdateHistoryRecord> GetUpdateHistory(int limit = 50)
        {
            return Database.Query("SELECT * FROM update_history ORDER BY created_at_utc DESC LIMIT ?1;", limit)
                .Select(r => new UpdateHistoryRecord
                {
                    Id = r.GetString("id"),
                    FromVersion = r.GetString("from_version"),
                    ToVersion = r.GetString("to_version"),
                    Status = r.GetString("status"),
                    Details = r.GetNullableString("details"),
                    CreatedAtUtc = r.GetDateTimeUtc("created_at_utc")
                }).ToList();
        }

        public void AddAuditLog(string action, string subject, string? details = null)
        {
            Database.Execute(
                "INSERT INTO audit_logs(id, action, subject, details, created_at_utc) VALUES (?1, ?2, ?3, ?4, ?5);",
                Guid.NewGuid().ToString("N"), action, subject, details, DateTime.UtcNow);
        }

        public List<AuditLogRecord> GetAuditLogs(int limit = 200)
        {
            return Database.Query("SELECT * FROM audit_logs ORDER BY created_at_utc DESC LIMIT ?1;", limit)
                .Select(r => new AuditLogRecord
                {
                    Id = r.GetString("id"),
                    Action = r.GetString("action"),
                    Subject = r.GetString("subject"),
                    Details = r.GetNullableString("details"),
                    CreatedAtUtc = r.GetDateTimeUtc("created_at_utc")
                }).ToList();
        }

        private void ImportLegacyDesktopXmlIfNeeded()
        {
            if (!File.Exists(LegacyXmlPath)) return;

            string importedFlag = Database.QueryScalar<string>("SELECT value FROM app_settings WHERE key='legacy_xml_imported';") ?? "";
            if (importedFlag == "true") return;

            try
            {
                var data = XElement.Load(LegacyXmlPath);
                if (data.Name != "desktop") return;

                var settings = GetSettings();
                settings.SiteName = (string?)data.Attribute("site") ?? settings.SiteName;
                if (int.TryParse((string?)data.Attribute("lang"), out int l) && l >= 1 && l <= 3) settings.Language = l;
                if (bool.TryParse((string?)data.Attribute("dark"), out bool d)) settings.DarkTheme = d;
                SaveSettings(settings);

                foreach (var dev in data.Elements("device"))
                {
                    string kind = (string?)dev.Attribute("kind") ?? "";
                    string name = (string?)dev.Attribute("name") ?? "Device";
                    string ip = (string?)dev.Attribute("ip") ?? "";
                    string id = (string?)dev.Attribute("id") ?? Guid.NewGuid().ToString("N");

                    if (kind == "doors")
                    {
                        if (GetDoors().All(x => x.Id != id))
                        {
                            UpsertDoor(new DoorConfig { Id = id, Name = name, Host = ip, CheckpointName = name });
                        }
                    }
                    else if (kind == "cameras")
                    {
                        if (GetCamera(id) is null)
                        {
                            UpsertCamera(new CameraConfig
                            {
                                Id = id,
                                Name = name,
                                Host = ip,
                                HttpsPort = 443,
                                Username = (string?)dev.Attribute("user") ?? "",
                                CheckpointName = name,
                                DirectionMode = CameraDirectionMode.Bidirectional
                            });
                        }
                    }
                }

                foreach (var plateEl in data.Elements("plate"))
                {
                    string camId = (string?)plateEl.Attribute("camera") ?? "";
                    string raw = (string?)plateEl.Attribute("number") ?? "";
                    if (!string.IsNullOrWhiteSpace(camId) && PlateNormalizer.TryNormalize(raw, out string norm, out _))
                    {
                        if (GetCamera(camId) != null && GetPlate(camId, norm) is null)
                        {
                            UpsertPlate(new PlateRecord
                            {
                                CameraId = camId,
                                RawPlate = raw,
                                NormalizedPlate = norm,
                                SyncStatus = PlateSyncStatus.LocalOnly
                            });
                        }
                    }
                }

                Database.RunInTransaction(db => UpsertSetting(db, "legacy_xml_imported", "true", DateTime.UtcNow));
            }
            catch
            {
                // Keep app bootable even if an old XML file is malformed
            }
        }

        public void Dispose()
        {
            Database.Dispose();
        }
    }
}
