using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace SmartVehicleAccess.Core.Models
{
    public enum CameraDirectionMode
    {
        EntryOnly = 0,
        ExitOnly = 1,
        Bidirectional = 2
    }

    public enum TrafficDirection
    {
        Entry = 0,
        Exit = 1,
        Uncertain = 2
    }

    public enum PlateSyncStatus
    {
        LocalOnly = 0,
        PendingWrite = 1,
        AlreadyOnDevice = 2,
        AddedAndVerified = 3,
        UnconfirmedAfterWrite = 4,
        BlockedConflict = 5,
        UnsupportedOrError = 6
    }

    public static class PlateNormalizer
    {
        public static bool TryNormalize(string? raw, out string normalized, out string? error)
        {
            normalized = string.Empty;
            error = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "Plate cannot be empty.";
                return false;
            }

            var sb = new StringBuilder(raw.Length);
            foreach (char ch in raw.Trim())
            {
                if (ch == ' ' || ch == '-') continue;
                char upper = ch;
                if (upper >= 'a' && upper <= 'z')
                {
                    upper = (char)(upper - ('a' - 'A'));
                }
                if (!((upper >= 'A' && upper <= 'Z') || (upper >= '0' && upper <= '9')))
                {
                    error = "Only ASCII letters A-Z, digits 0-9, spaces, and hyphens are allowed.";
                    return false;
                }
                if (sb.Length >= 32)
                {
                    error = "Normalized plate cannot exceed 32 characters.";
                    return false;
                }
                sb.Append(upper);
            }

            if (sb.Length == 0)
            {
                error = "Plate cannot be empty after removing spaces and hyphens.";
                return false;
            }

            normalized = sb.ToString();
            return true;
        }
    }

    public static class SensitiveDataRedactor
    {
        public static string Redact(string? input, params string?[] secrets)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            string result = input;
            foreach (var secret in secrets)
            {
                if (!string.IsNullOrEmpty(secret))
                {
                    result = result.Replace(secret, "***REDACTED***", StringComparison.Ordinal);
                }
            }
            // Strip any embedded credentials in URLs like https://user:pass@host
            result = Regex.Replace(result, @"(https?://)([^:/\s]+):([^@/\s]+)@", "$1$2:***REDACTED***@", RegexOptions.IgnoreCase);
            return result;
        }
    }

    public sealed class CameraConfig
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = string.Empty;
        public string Host { get; set; } = string.Empty;
        public int HttpsPort { get; set; } = 443;
        public string Username { get; set; } = string.Empty;
        public string CheckpointName { get; set; } = "Main Gate";
        public CameraDirectionMode DirectionMode { get; set; } = CameraDirectionMode.Bidirectional;
        public string EntryDirectionTokens { get; set; } = "enter,entry,in,forward,approach,incoming";
        public string ExitDirectionTokens { get; set; } = "exit,out,reverse,leave,outgoing";
        public string? PinnedCertThumbprint { get; set; }
        public string? Model { get; set; }
        public string? FirmwareVersion { get; set; }
        public string? SerialNumber { get; set; }
        public string? AppliedProfileId { get; set; }
        public string? AppliedDocRef { get; set; }
        public string ConnectionStatus { get; set; } = "Unverified";
        public DateTime? LastConnectedAtUtc { get; set; }
        public DateTime? LastDisconnectedAtUtc { get; set; }
        public string? LastError { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class DoorConfig
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = string.Empty;
        public string Host { get; set; } = string.Empty;
        public string CheckpointName { get; set; } = "Main Gate";
        public string Status { get; set; } = "Unverified";
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class PlateRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string CameraId { get; set; } = string.Empty;
        public string RawPlate { get; set; } = string.Empty;
        public string NormalizedPlate { get; set; } = string.Empty;
        public PlateSyncStatus SyncStatus { get; set; } = PlateSyncStatus.LocalOnly;
        public DateTime? LastConfirmedAtUtc { get; set; }
        public DateTime? LastSyncAttemptAtUtc { get; set; }
        public string? LastError { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class PassageRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string CameraId { get; set; } = string.Empty;
        public string CameraName { get; set; } = string.Empty;
        public string CheckpointName { get; set; } = string.Empty;
        public string DeviceEventId { get; set; } = string.Empty;
        public string RawPlate { get; set; } = string.Empty;
        public string NormalizedPlate { get; set; } = string.Empty;
        public DateTime CapturedAtUtc { get; set; }
        public DateTime ReceivedAtUtc { get; set; }
        public string RawDirection { get; set; } = string.Empty;
        public TrafficDirection ResolvedDirection { get; set; } = TrafficDirection.Uncertain;
        public int OccupancyDelta { get; set; }
        public bool IsLate { get; set; }
        public double Confidence { get; set; }
        public string? Notes { get; set; }
    }

    public sealed class ConnectionOutageRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string CameraId { get; set; } = string.Empty;
        public string CameraName { get; set; } = string.Empty;
        public DateTime StartedAtUtc { get; set; }
        public DateTime? EndedAtUtc { get; set; }
        public string Reason { get; set; } = string.Empty;
    }

    public enum AutoUpdateMode
    {
        ManualOnly = 0,
        CheckAndNotify = 1,
        AutoDownloadAndUpdate = 2
    }

    public sealed class AppSettingsRecord
    {
        public string SiteName { get; set; } = string.Empty;
        public int Language { get; set; } = 1; // 1=RU, 2=EN, 3=HY
        public bool DarkTheme { get; set; }
        public int DedupWindowSeconds { get; set; } = 5;
        public int LateArrivalGraceSeconds { get; set; } = 15;
        public AutoUpdateMode UpdateMode { get; set; } = AutoUpdateMode.AutoDownloadAndUpdate;
        public int UpdateCheckIntervalMinutes { get; set; } = 30;
    }

    public sealed class ParkingSummary
    {
        public int CurrentOccupancy { get; set; }
        public int EntriesToday { get; set; }
        public int ExitsToday { get; set; }
        public int UncertainToday { get; set; }
        public int TotalPassages { get; set; }
        public int ConnectedCameras { get; set; }
        public int TotalCameras { get; set; }
        public int TotalDoors { get; set; }
        public int ActiveOutages { get; set; }
    }

    public sealed class UpdateHistoryRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string FromVersion { get; set; } = string.Empty;
        public string ToVersion { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string? Details { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class AuditLogRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Action { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string? Details { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
