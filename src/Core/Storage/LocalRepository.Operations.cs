using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SmartVehicleAccess.Core.Models;

namespace SmartVehicleAccess.Core.Storage
{
    public sealed class OperatorUsersAndDoorsSchemaMigration : IMigrationStep
    {
        public int Version => 3;
        public string Name => "OperatorUsersAndDoorsSchema";

        public void Apply(SqliteDatabase db)
        {
            db.Exec(@"
CREATE TABLE IF NOT EXISTS operators (
    id TEXT PRIMARY KEY,
    username TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    role_name TEXT NOT NULL DEFAULT 'SecurityOperator',
    active INTEGER NOT NULL DEFAULT 1,
    notes TEXT NULL,
    last_login_at_utc TEXT NULL,
    created_at_utc TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS door_events (
    id TEXT PRIMARY KEY,
    door_id TEXT NOT NULL,
    door_name TEXT NOT NULL,
    checkpoint_name TEXT NOT NULL,
    command_status TEXT NOT NULL,
    physical_status TEXT NOT NULL,
    request_id TEXT NULL,
    details TEXT NULL,
    recorded_at_utc TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_door_events_time ON door_events(door_id, recorded_at_utc DESC);
");

            var doorCols = new HashSet<string>(
                db.Query("PRAGMA table_info(doors);").Select(r => r.GetString("name")),
                StringComparer.OrdinalIgnoreCase);

            if (!doorCols.Contains("command_status"))
            {
                db.Exec("ALTER TABLE doors ADD COLUMN command_status TEXT NOT NULL DEFAULT 'IDLE';");
            }
            if (!doorCols.Contains("physical_status"))
            {
                db.Exec("ALTER TABLE doors ADD COLUMN physical_status TEXT NOT NULL DEFAULT 'UNKNOWN';");
            }
            if (!doorCols.Contains("last_event_at_utc"))
            {
                db.Exec("ALTER TABLE doors ADD COLUMN last_event_at_utc TEXT NULL;");
            }
        }
    }

    public sealed partial class LocalRepository
    {
        public static readonly string[] BuiltInRoles =
        {
            "Administrator",
            "SecurityOperator",
            "Auditor",
            "ApiIntegrator"
        };

        public List<OperatorRecord> GetOperators(bool seedDefaultIfEmpty = true)
        {
            var rows = Database.Query("SELECT * FROM operators ORDER BY active DESC, username ASC;");
            if (rows.Count == 0 && seedDefaultIfEmpty)
            {
                string currentUser = string.IsNullOrWhiteSpace(Environment.UserName) ? "operator" : Environment.UserName.Trim();
                UpsertOperator(new OperatorRecord
                {
                    Username = currentUser,
                    DisplayName = currentUser,
                    RoleName = "Administrator",
                    Active = true,
                    Notes = "Initial Windows desktop operator",
                    LastLoginAtUtc = DateTime.UtcNow
                });
                rows = Database.Query("SELECT * FROM operators ORDER BY active DESC, username ASC;");
            }

            return rows.Select(r => new OperatorRecord
            {
                Id = r.GetString("id"),
                Username = r.GetString("username"),
                DisplayName = r.GetString("display_name"),
                RoleName = r.GetString("role_name", "SecurityOperator"),
                Active = r.GetBool("active", true),
                Notes = r.GetNullableString("notes"),
                LastLoginAtUtc = r.GetNullableDateTimeUtc("last_login_at_utc"),
                CreatedAtUtc = r.GetDateTimeUtc("created_at_utc"),
                UpdatedAtUtc = r.GetDateTimeUtc("updated_at_utc")
            }).ToList();
        }

        public void UpsertOperator(OperatorRecord op)
        {
            if (string.IsNullOrWhiteSpace(op.Username))
            {
                throw new InvalidOperationException("Operator username is required.");
            }
            if (string.IsNullOrWhiteSpace(op.Id)) op.Id = Guid.NewGuid().ToString("N");
            DateTime now = DateTime.UtcNow;
            op.UpdatedAtUtc = now;
            string cleanUser = op.Username.Trim();
            string cleanDisplay = string.IsNullOrWhiteSpace(op.DisplayName) ? cleanUser : op.DisplayName.Trim();
            string cleanRole = BuiltInRoles.Contains(op.RoleName) ? op.RoleName : "SecurityOperator";

            if (!op.Active || cleanRole != "Administrator")
            {
                int otherAdmins = Database.QueryScalar<int>(
                    "SELECT COUNT(*) FROM operators WHERE id!=?1 AND active=1 AND role_name='Administrator';",
                    op.Id);
                int totalExisting = Database.QueryScalar<int>("SELECT COUNT(*) FROM operators;");
                if (totalExisting > 0 && otherAdmins == 0)
                {
                    var current = Database.Query("SELECT active, role_name FROM operators WHERE id=?1 LIMIT 1;", op.Id);
                    if (current.Count > 0 && current[0].GetBool("active", true) && current[0].GetString("role_name") == "Administrator")
                    {
                        throw new InvalidOperationException("At least one active Administrator operator must remain.");
                    }
                }
            }

            Database.Execute(
                @"INSERT INTO operators(id, username, display_name, role_name, active, notes, last_login_at_utc, created_at_utc, updated_at_utc)
                  VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9)
                  ON CONFLICT(id) DO UPDATE SET
                    username=excluded.username, display_name=excluded.display_name, role_name=excluded.role_name,
                    active=excluded.active, notes=excluded.notes, last_login_at_utc=excluded.last_login_at_utc,
                    updated_at_utc=excluded.updated_at_utc;",
                op.Id, cleanUser, cleanDisplay, cleanRole, op.Active ? 1 : 0, op.Notes, op.LastLoginAtUtc, op.CreatedAtUtc, now);
        }

        public void DeleteOperator(string operatorId)
        {
            var rows = Database.Query("SELECT active, role_name, username FROM operators WHERE id=?1 LIMIT 1;", operatorId);
            if (rows.Count == 0) return;

            if (rows[0].GetBool("active", true) && rows[0].GetString("role_name") == "Administrator")
            {
                int otherAdmins = Database.QueryScalar<int>(
                    "SELECT COUNT(*) FROM operators WHERE id!=?1 AND active=1 AND role_name='Administrator';",
                    operatorId);
                if (otherAdmins == 0)
                {
                    throw new InvalidOperationException("Cannot delete the last active Administrator.");
                }
            }

            Database.Execute("DELETE FROM operators WHERE id=?1;", operatorId);
            AddAuditLog("OPERATOR_DELETED", operatorId, rows[0].GetString("username"));
        }

        public DoorConfig? FindDoorByIdOrCheckpoint(string doorIdOrCheckpoint)
        {
            string input = (doorIdOrCheckpoint ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(input)) return null;
            return GetDoors().FirstOrDefault(d =>
                string.Equals(d.Id, input, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.CheckpointName, input, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.Name, input, StringComparison.OrdinalIgnoreCase));
        }

        public void RecordDoorEvent(string doorIdOrCheckpoint, string? commandStatus, string? physicalStatus, string? requestId = null, string? details = null)
        {
            DateTime now = DateTime.UtcNow;
            var door = FindDoorByIdOrCheckpoint(doorIdOrCheckpoint);
            string resolvedDoorId = door?.Id ?? doorIdOrCheckpoint;
            string doorName = door?.Name ?? doorIdOrCheckpoint;
            string checkpoint = door?.CheckpointName ?? doorIdOrCheckpoint;
            string cmd = string.IsNullOrWhiteSpace(commandStatus) ? (door?.CommandStatus ?? "IDLE") : commandStatus.Trim().ToUpperInvariant();
            string phys = string.IsNullOrWhiteSpace(physicalStatus) ? (door?.PhysicalStatus ?? "UNKNOWN") : physicalStatus.Trim().ToUpperInvariant();

            if (door != null)
            {
                door.CommandStatus = cmd;
                door.PhysicalStatus = phys;
                door.LastEventAtUtc = now;
                door.Status = $"{cmd} / {phys}";
                UpsertDoor(door);
            }

            Database.Execute(
                @"INSERT INTO door_events(id, door_id, door_name, checkpoint_name, command_status, physical_status, request_id, details, recorded_at_utc)
                  VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9);",
                Guid.NewGuid().ToString("N"), resolvedDoorId, doorName, checkpoint, cmd, phys, requestId, details, now);
        }

        public List<DoorEventRecord> GetDoorEvents(string? doorId = null, int limit = 100)
        {
            var rows = string.IsNullOrWhiteSpace(doorId)
                ? Database.Query("SELECT * FROM door_events ORDER BY recorded_at_utc DESC LIMIT ?1;", Math.Clamp(limit, 1, 500))
                : Database.Query("SELECT * FROM door_events WHERE door_id=?1 ORDER BY recorded_at_utc DESC LIMIT ?2;", doorId, Math.Clamp(limit, 1, 500));

            return rows.Select(r => new DoorEventRecord
            {
                Id = r.GetString("id"),
                DoorId = r.GetString("door_id"),
                DoorName = r.GetString("door_name"),
                CheckpointName = r.GetString("checkpoint_name"),
                CommandStatus = r.GetString("command_status"),
                PhysicalStatus = r.GetString("physical_status"),
                RequestId = r.GetNullableString("request_id"),
                Details = r.GetNullableString("details"),
                RecordedAtUtc = r.GetDateTimeUtc("recorded_at_utc")
            }).ToList();
        }

        public string RestoreBackupSnapshot(string backupFilePath)
        {
            if (!File.Exists(backupFilePath))
            {
                throw new FileNotFoundException("Backup file not found.", backupFilePath);
            }

            using (var checkDb = new SqliteDatabase(backupFilePath))
            {
                var integrity = checkDb.Query("PRAGMA integrity_check;");
                bool ok = integrity.Count > 0 && string.Equals(integrity[0].GetString("integrity_check"), "ok", StringComparison.OrdinalIgnoreCase);
                if (!ok)
                {
                    throw new InvalidOperationException("Selected backup failed SQLite integrity check.");
                }
            }

            string safetySnapshot = CreateBackupSnapshot("pre-restore");
            Database.Dispose();
            foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
            {
                string sidecar = DatabasePath + suffix;
                if (File.Exists(sidecar)) File.Delete(sidecar);
            }
            File.Copy(backupFilePath, DatabasePath, overwrite: true);
            return safetySnapshot;
        }
    }
}
