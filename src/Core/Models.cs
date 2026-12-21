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
        public string CommandStatus { get; set; } = "IDLE";
        public string PhysicalStatus { get; set; } = "UNKNOWN";
        public DateTime? LastEventAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class OperatorRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Username { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string RoleName { get; set; } = "SecurityOperator"; // Administrator | SecurityOperator | Auditor | ApiIntegrator
        public bool Active { get; set; } = true;
        public string? Notes { get; set; }
        public DateTime? LastLoginAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class DoorEventRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string DoorId { get; set; } = string.Empty;
        public string DoorName { get; set; } = string.Empty;
        public string CheckpointName { get; set; } = string.Empty;
        public string CommandStatus { get; set; } = string.Empty;
        public string PhysicalStatus { get; set; } = string.Empty;
        public string? RequestId { get; set; }
        public string? Details { get; set; }
        public DateTime RecordedAtUtc { get; set; } = DateTime.UtcNow;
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
        public int ActiveAccessRequests { get; set; }
        public int OpenViolations { get; set; }
        public int ActiveApiClients { get; set; }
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

    public enum ApiRole
    {
        ReadOnly = 0,
        AnprBridge = 1,
        Integration = 2
    }

    public enum OutboundAuthMode
    {
        ApiKeyHeader = 0,
        BearerToken = 1,
        HmacSha256 = 2
    }

    public sealed class ApiClientRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = string.Empty;
        public ApiRole Role { get; set; } = ApiRole.Integration;
        public string KeyPrefix { get; set; } = string.Empty;
        public string KeyHashSha256 { get; set; } = string.Empty;
        public bool RequireHmac { get; set; } = true;
        public int RateLimitPerMinute { get; set; } = 120;
        public string AllowedIps { get; set; } = "127.0.0.1,::1";
        public bool Active { get; set; } = true;
        public DateTime? LastUsedAtUtc { get; set; }
        public int? LastStatusCode { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class ApiRequestLogRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Direction { get; set; } = "INBOUND"; // INBOUND | OUTBOUND
        public string Method { get; set; } = "GET";
        public string Path { get; set; } = "/";
        public string? ClientId { get; set; }
        public int StatusCode { get; set; }
        public bool Ok { get; set; }
        public long LatencyMs { get; set; }
        public string? Summary { get; set; }
        public string? ErrorMessage { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class OutboundApiConfig
    {
        public string Id { get; set; } = "primary-auth";
        public string Name { get; set; } = "External Authorization API";
        public string BaseUrl { get; set; } = string.Empty;
        public string SyncPath { get; set; } = "/api/v1/access/authorized";
        public OutboundAuthMode AuthMode { get; set; } = OutboundAuthMode.HmacSha256;
        public string HeaderName { get; set; } = "X-API-Key";
        public string? PinnedCertThumbprint { get; set; }
        public bool Enabled { get; set; }
        public int PollIntervalSeconds { get; set; } = 30;
        public DateTime? LastSyncAtUtc { get; set; }
        public string? LastStatus { get; set; }
        public string? LastError { get; set; }
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class AccessRequestRecord
    {
        public string Id { get; set; } = string.Empty;
        public string LicensePlate { get; set; } = string.Empty;
        public string NormalizedPlate { get; set; } = string.Empty;
        public string CheckpointName { get; set; } = string.Empty;
        public string DoorId { get; set; } = string.Empty;
        public string Command { get; set; } = "OPEN";
        public string? ExternalUserId { get; set; }
        public string Source { get; set; } = "API";
        public string Status { get; set; } = "REQUEST_RECEIVED";
        public DateTime RequestedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime ExpiresAtUtc { get; set; } = DateTime.UtcNow.AddSeconds(60);
        public DateTime? OpenedAtUtc { get; set; }
        public DateTime? ClosedAtUtc { get; set; }
        public int VehicleCount { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class ViolationRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string? RequestId { get; set; }
        public string? PassageId { get; set; }
        public string? CameraId { get; set; }
        public string CheckpointName { get; set; } = string.Empty;
        public string Kind { get; set; } = "UNAUTHORIZED_VEHICLE";
        public string Severity { get; set; } = "HIGH"; // LOW | MEDIUM | HIGH | CRITICAL
        public string ReviewStatus { get; set; } = "OPEN"; // OPEN | IN_REVIEW | RESOLVED | DISMISSED
        public string? ExpectedPlate { get; set; }
        public string? ActualPlate { get; set; }
        public string? Details { get; set; }
        public string? AdminComment { get; set; }
        public DateTime? ReviewedAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
