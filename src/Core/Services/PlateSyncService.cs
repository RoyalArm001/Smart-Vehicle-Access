using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SmartVehicleAccess.Core.Hikvision;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Security;
using SmartVehicleAccess.Core.Storage;

namespace SmartVehicleAccess.Core.Services
{
    public sealed class PlateSyncOutcome
    {
        public bool Success { get; init; }
        public PlateRecord? Record { get; init; }
        public PlateSyncStatus Status { get; init; }
        public int WriteCommandsSent { get; init; }
        public int ReadCommandsSent { get; init; }
        public string Message { get; init; } = string.Empty;
        public UnsupportedOperationDiagnostic? Unsupported { get; init; }
    }

    public sealed class PlateSyncService
    {
        private readonly LocalRepository _repo;
        private readonly ICredentialStore _creds;
        private readonly IHikvisionIsapiService _isapi;
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new ConcurrentDictionary<string, SemaphoreSlim>();

        public PlateSyncService(
            LocalRepository repo,
            ICredentialStore creds,
            IHikvisionIsapiService isapi)
        {
            _repo = repo;
            _creds = creds;
            _isapi = isapi;
        }

        public async Task<PlateSyncOutcome> AddAndSyncPlateAsync(
            string cameraId,
            string rawPlate,
            CancellationToken ct = default)
        {
            if (!PlateNormalizer.TryNormalize(rawPlate, out string normalized, out string? normErr))
            {
                return new PlateSyncOutcome
                {
                    Success = false,
                    Status = PlateSyncStatus.UnsupportedOrError,
                    Message = normErr ?? "Invalid license plate."
                };
            }

            string lockKey = $"{cameraId}:{normalized}";
            SemaphoreSlim gate = _locks.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));

            // Prevent double-click duplicate processing: wait cleanly if in progress
            if (!await gate.WaitAsync(0, ct).ConfigureAwait(false))
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var settled = _repo.GetPlate(cameraId, normalized);
                    if (settled != null && (settled.SyncStatus == PlateSyncStatus.AlreadyOnDevice
                        || settled.SyncStatus == PlateSyncStatus.AddedAndVerified
                        || settled.SyncStatus == PlateSyncStatus.BlockedConflict))
                    {
                        return new PlateSyncOutcome
                        {
                            Success = settled.SyncStatus != PlateSyncStatus.BlockedConflict,
                            Record = settled,
                            Status = settled.SyncStatus,
                            WriteCommandsSent = 0,
                            ReadCommandsSent = 0,
                            Message = "Duplicate request coalesced with already completed sync."
                        };
                    }
                }
                finally
                {
                    gate.Release();
                }

                await gate.WaitAsync(ct).ConfigureAwait(false);
            }

            try
            {
                CameraConfig? camera = _repo.GetCamera(cameraId);
                if (camera is null)
                {
                    return new PlateSyncOutcome
                    {
                        Success = false,
                        Status = PlateSyncStatus.UnsupportedOrError,
                        Message = "Selected camera not found."
                    };
                }

                PlateRecord record = _repo.GetPlate(cameraId, normalized) ?? new PlateRecord
                {
                    CameraId = cameraId,
                    RawPlate = rawPlate.Trim(),
                    NormalizedPlate = normalized,
                    SyncStatus = PlateSyncStatus.LocalOnly,
                    CreatedAtUtc = DateTime.UtcNow
                };

                bool wasUnconfirmedAfterWrite = record.SyncStatus == PlateSyncStatus.UnconfirmedAfterWrite;
                record.RawPlate = rawPlate.Trim();
                record.LastSyncAttemptAtUtc = DateTime.UtcNow;

                string? password = _creds.GetCameraPassword(cameraId);
                if (string.IsNullOrEmpty(password))
                {
                    if (record.SyncStatus != PlateSyncStatus.UnconfirmedAfterWrite)
                    {
                        record.SyncStatus = PlateSyncStatus.LocalOnly;
                    }
                    record.LastError = "Saved locally. Connect camera with password to synchronize with device.";
                    _repo.UpsertPlate(record);
                    return new PlateSyncOutcome
                    {
                        Success = true,
                        Record = record,
                        Status = record.SyncStatus,
                        WriteCommandsSent = 0,
                        ReadCommandsSent = 0,
                        Message = record.LastError
                    };
                }

                int reads = 0;
                int writes = 0;

                // 1. Read camera blocklist first to detect forbidden conflicts
                var blockRead = await _isapi.ReadPlateListAsync(camera, password, "blackList", ct).ConfigureAwait(false);
                reads++;
                if (!blockRead.IsSupported)
                {
                    record.SyncStatus = PlateSyncStatus.UnsupportedOrError;
                    record.LastError = blockRead.ErrorMessage;
                    _repo.UpsertPlate(record);
                    return new PlateSyncOutcome
                    {
                        Success = false,
                        Record = record,
                        Status = PlateSyncStatus.UnsupportedOrError,
                        WriteCommandsSent = 0,
                        ReadCommandsSent = reads,
                        Message = blockRead.ErrorMessage ?? "Camera firmware does not support list inspection.",
                        Unsupported = blockRead.Unsupported
                    };
                }

                if (blockRead.Success && blockRead.Entries.Any(e => e.NormalizedPlate == normalized))
                {
                    record.SyncStatus = PlateSyncStatus.BlockedConflict;
                    record.LastError = "Conflict: plate exists in camera forbidden/blocklist. Active restriction was not modified.";
                    _repo.UpsertPlate(record);
                    _repo.AddAuditLog("PLATE_BLOCKLIST_CONFLICT", $"{camera.Id}:{normalized}", record.LastError);
                    return new PlateSyncOutcome
                    {
                        Success = false,
                        Record = record,
                        Status = PlateSyncStatus.BlockedConflict,
                        WriteCommandsSent = 0,
                        ReadCommandsSent = reads,
                        Message = record.LastError
                    };
                }

                // 2. Read camera allowlist (paginated) BEFORE writing
                var allowRead = await _isapi.ReadPlateListAsync(camera, password, "whiteList", ct).ConfigureAwait(false);
                reads++;
                if (!allowRead.IsSupported)
                {
                    record.SyncStatus = PlateSyncStatus.UnsupportedOrError;
                    record.LastError = allowRead.ErrorMessage;
                    _repo.UpsertPlate(record);
                    return new PlateSyncOutcome
                    {
                        Success = false,
                        Record = record,
                        Status = PlateSyncStatus.UnsupportedOrError,
                        WriteCommandsSent = 0,
                        ReadCommandsSent = reads,
                        Message = allowRead.ErrorMessage ?? "Camera firmware does not support allowlist inspection.",
                        Unsupported = allowRead.Unsupported
                    };
                }

                if (!allowRead.Success)
                {
                    record.SyncStatus = wasUnconfirmedAfterWrite
                        ? PlateSyncStatus.UnconfirmedAfterWrite
                        : PlateSyncStatus.LocalOnly;
                    record.LastError = allowRead.ErrorMessage;
                    _repo.UpsertPlate(record);
                    return new PlateSyncOutcome
                    {
                        Success = false,
                        Record = record,
                        Status = record.SyncStatus,
                        WriteCommandsSent = 0,
                        ReadCommandsSent = reads,
                        Message = allowRead.ErrorMessage ?? "Could not read camera allowlist."
                    };
                }

                if (allowRead.Entries.Any(e => e.NormalizedPlate == normalized))
                {
                    DateTime confirmedUtc = DateTime.UtcNow;
                    record.SyncStatus = wasUnconfirmedAfterWrite
                        ? PlateSyncStatus.AddedAndVerified
                        : PlateSyncStatus.AlreadyOnDevice;
                    record.LastConfirmedAtUtc = confirmedUtc;
                    record.LastError = null;
                    _repo.UpsertPlate(record);
                    _repo.AddAuditLog("PLATE_ALREADY_ON_CAMERA", $"{camera.Id}:{normalized}", $"Status={record.SyncStatus}; Writes=0");
                    return new PlateSyncOutcome
                    {
                        Success = true,
                        Record = record,
                        Status = record.SyncStatus,
                        WriteCommandsSent = 0,
                        ReadCommandsSent = reads,
                        Message = wasUnconfirmedAfterWrite
                            ? "Verified on camera after prior unconfirmed write (0 new writes)."
                            : "Already present in camera allowlist (0 writes)."
                    };
                }

                // 3. Plate is missing -> send single-record add command (NEVER full-list overwrite)
                record.SyncStatus = PlateSyncStatus.PendingWrite;
                _repo.UpsertPlate(record);

                writes++;
                var writeRes = await _isapi.AddSinglePlateRecordAsync(camera, password, record.RawPlate, normalized, ct).ConfigureAwait(false);
                if (!writeRes.IsSupported)
                {
                    record.SyncStatus = PlateSyncStatus.UnsupportedOrError;
                    record.LastError = writeRes.ErrorMessage;
                    _repo.UpsertPlate(record);
                    return new PlateSyncOutcome
                    {
                        Success = false,
                        Record = record,
                        Status = PlateSyncStatus.UnsupportedOrError,
                        WriteCommandsSent = writes,
                        ReadCommandsSent = reads,
                        Message = writeRes.ErrorMessage ?? "Single-record write not supported.",
                        Unsupported = writeRes.Unsupported
                    };
                }

                if (!writeRes.Success)
                {
                    record.SyncStatus = writeRes.IsUncertainConnectionDrop
                        ? PlateSyncStatus.UnconfirmedAfterWrite
                        : PlateSyncStatus.UnsupportedOrError;
                    record.LastError = writeRes.ErrorMessage;
                    _repo.UpsertPlate(record);
                    _repo.AddAuditLog("PLATE_WRITE_UNCONFIRMED", $"{camera.Id}:{normalized}", writeRes.ErrorMessage);
                    return new PlateSyncOutcome
                    {
                        Success = false,
                        Record = record,
                        Status = record.SyncStatus,
                        WriteCommandsSent = writes,
                        ReadCommandsSent = reads,
                        Message = writeRes.ErrorMessage ?? "Result not yet confirmed."
                    };
                }

                // 4. Readback verification from camera
                var verifyRead = await _isapi.ReadPlateListAsync(camera, password, "whiteList", ct).ConfigureAwait(false);
                reads++;
                if (!verifyRead.Success)
                {
                    record.SyncStatus = PlateSyncStatus.UnconfirmedAfterWrite;
                    record.LastError = verifyRead.ErrorMessage ?? "Write sent, but readback failed.";
                    _repo.UpsertPlate(record);
                    return new PlateSyncOutcome
                    {
                        Success = false,
                        Record = record,
                        Status = PlateSyncStatus.UnconfirmedAfterWrite,
                        WriteCommandsSent = writes,
                        ReadCommandsSent = reads,
                        Message = record.LastError
                    };
                }

                if (verifyRead.Entries.Any(e => e.NormalizedPlate == normalized))
                {
                    DateTime confirmedUtc = DateTime.UtcNow;
                    record.SyncStatus = PlateSyncStatus.AddedAndVerified;
                    record.LastConfirmedAtUtc = confirmedUtc;
                    record.LastError = null;
                    _repo.UpsertPlate(record);
                    _repo.AddAuditLog("PLATE_ADDED_AND_VERIFIED", $"{camera.Id}:{normalized}", $"ConfirmedAt={confirmedUtc:O}");
                    return new PlateSyncOutcome
                    {
                        Success = true,
                        Record = record,
                        Status = PlateSyncStatus.AddedAndVerified,
                        WriteCommandsSent = writes,
                        ReadCommandsSent = reads,
                        Message = "Added and verified on camera."
                    };
                }

                record.SyncStatus = PlateSyncStatus.UnconfirmedAfterWrite;
                record.LastError = "Write acknowledged, but plate was not returned by camera readback.";
                _repo.UpsertPlate(record);
                return new PlateSyncOutcome
                {
                    Success = false,
                    Record = record,
                    Status = PlateSyncStatus.UnconfirmedAfterWrite,
                    WriteCommandsSent = writes,
                    ReadCommandsSent = reads,
                    Message = record.LastError
                };
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<CameraPlateListResult> RefreshCameraAllowlistAsync(string cameraId, CancellationToken ct = default)
        {
            CameraConfig? camera = _repo.GetCamera(cameraId);
            if (camera is null)
            {
                return new CameraPlateListResult { Success = false, IsSupported = false, ErrorMessage = "Camera not found." };
            }

            string? password = _creds.GetCameraPassword(cameraId);
            if (string.IsNullOrEmpty(password))
            {
                return new CameraPlateListResult { Success = false, IsSupported = true, ErrorMessage = "Missing DPAPI camera password." };
            }

            var allow = await _isapi.ReadPlateListAsync(camera, password, "whiteList", ct).ConfigureAwait(false);
            if (!allow.Success) return allow;

            DateTime now = DateTime.UtcNow;
            var devicePlates = new HashSet<string>(allow.Entries.Select(e => e.NormalizedPlate), StringComparer.Ordinal);
            foreach (var entry in allow.Entries)
            {
                var existing = _repo.GetPlate(cameraId, entry.NormalizedPlate);
                if (existing is null)
                {
                    _repo.UpsertPlate(new PlateRecord
                    {
                        CameraId = cameraId,
                        RawPlate = entry.RawPlate,
                        NormalizedPlate = entry.NormalizedPlate,
                        SyncStatus = PlateSyncStatus.AlreadyOnDevice,
                        LastConfirmedAtUtc = now,
                        LastSyncAttemptAtUtc = now
                    });
                }
                else
                {
                    existing.SyncStatus = existing.SyncStatus == PlateSyncStatus.PendingWrite || existing.SyncStatus == PlateSyncStatus.UnconfirmedAfterWrite
                        ? PlateSyncStatus.AddedAndVerified
                        : PlateSyncStatus.AlreadyOnDevice;
                    existing.LastConfirmedAtUtc = now;
                    existing.LastError = null;
                    _repo.UpsertPlate(existing);
                }
            }

            foreach (var local in _repo.GetPlates(cameraId))
            {
                if (!devicePlates.Contains(local.NormalizedPlate)
                    && (local.SyncStatus == PlateSyncStatus.AlreadyOnDevice || local.SyncStatus == PlateSyncStatus.AddedAndVerified))
                {
                    local.SyncStatus = PlateSyncStatus.LocalOnly;
                    local.LastError = "Not currently present in camera allowlist.";
                    _repo.UpsertPlate(local);
                }
            }

            return allow;
        }
    }
}
