using System;
using System.Collections.Generic;
using System.Linq;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Storage;

namespace SmartVehicleAccess.Core.Services
{
    public sealed class AccessRequestSubmitOutcome
    {
        public bool Accepted { get; init; }
        public bool Deduplicated { get; init; }
        public bool Conflict { get; init; }
        public AccessRequestRecord? Request { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    public sealed class DoorEventOutcome
    {
        public bool Accepted { get; init; }
        public AccessRequestRecord? Request { get; init; }
        public ViolationRecord? Violation { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    public sealed class AccessCorrelationService
    {
        private readonly LocalRepository _repo;

        public AccessCorrelationService(LocalRepository repo)
        {
            _repo = repo;
        }

        public AccessRequestSubmitOutcome SubmitAccessRequest(
            string requestId,
            string rawPlate,
            string checkpointOrDoorId,
            string command,
            DateTime requestedAtUtc,
            int windowSeconds = 60,
            string? externalUserId = null,
            string source = "API")
        {
            if (string.IsNullOrWhiteSpace(requestId))
                return new AccessRequestSubmitOutcome { Accepted = false, Message = "requestId is required." };
            if (!string.Equals(command, "OPEN", StringComparison.OrdinalIgnoreCase))
                return new AccessRequestSubmitOutcome { Accepted = false, Message = "Only command 'OPEN' is supported." };
            if (!PlateNormalizer.TryNormalize(rawPlate, out string normalized, out string? plateErr))
                return new AccessRequestSubmitOutcome { Accepted = false, Message = plateErr ?? "Invalid license plate." };

            string checkpoint = ResolveCheckpointName(checkpointOrDoorId, out string doorId);
            var existing = _repo.GetAccessRequest(requestId.Trim());
            if (existing != null)
            {
                bool same = existing.NormalizedPlate == normalized
                            && string.Equals(existing.CheckpointName, checkpoint, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(existing.ExternalUserId ?? "", externalUserId ?? "", StringComparison.Ordinal);
                if (!same)
                {
                    return new AccessRequestSubmitOutcome
                    {
                        Accepted = false,
                        Conflict = true,
                        Request = existing,
                        Message = "Idempotency conflict: requestId already exists with different parameters."
                    };
                }
                return new AccessRequestSubmitOutcome
                {
                    Accepted = true,
                    Deduplicated = true,
                    Request = existing,
                    Message = "Deduplicated existing request."
                };
            }

            DateTime reqUtc = requestedAtUtc.Kind == DateTimeKind.Utc ? requestedAtUtc : requestedAtUtc.ToUniversalTime();
            int clampedWindow = Math.Clamp(windowSeconds, 5, 3600);
            var rec = new AccessRequestRecord
            {
                Id = requestId.Trim(),
                LicensePlate = rawPlate.Trim(),
                NormalizedPlate = normalized,
                CheckpointName = checkpoint,
                DoorId = doorId,
                Command = "OPEN",
                ExternalUserId = string.IsNullOrWhiteSpace(externalUserId) ? null : externalUserId.Trim(),
                Source = source,
                Status = "COMMAND_SENT",
                RequestedAtUtc = reqUtc,
                ExpiresAtUtc = reqUtc.AddSeconds(clampedWindow),
                CreatedAtUtc = DateTime.UtcNow
            };
            _repo.UpsertAccessRequest(rec);
            _repo.AddAuditLog("ACCESS_REQUEST_ACCEPTED", rec.Id, $"Plate={rec.NormalizedPlate}; Checkpoint={rec.CheckpointName}; Source={source}");

            return new AccessRequestSubmitOutcome
            {
                Accepted = true,
                Deduplicated = false,
                Request = rec,
                Message = "Access request accepted (COMMAND_SENT)."
            };
        }

        public DoorEventOutcome ProcessDoorEvent(
            string doorIdOrCheckpoint,
            string? requestId,
            string kind,
            DateTime timestampUtc,
            int accessWindowSeconds = 60)
        {
            string normKind = (kind ?? string.Empty).Trim().ToUpperInvariant();
            string[] validKinds = { "OPENING", "OPENED", "CLOSED", "OFFLINE", "TIMEOUT", "FAILED" };
            if (!validKinds.Contains(normKind))
            {
                return new DoorEventOutcome { Accepted = false, Message = $"Unsupported door event kind '{kind}'." };
            }

            DateTime ts = timestampUtc.Kind == DateTimeKind.Utc ? timestampUtc : timestampUtc.ToUniversalTime();
            var door = _repo.GetDoors().FirstOrDefault(d =>
                string.Equals(d.Id, doorIdOrCheckpoint, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.CheckpointName, doorIdOrCheckpoint, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.Name, doorIdOrCheckpoint, StringComparison.OrdinalIgnoreCase));

            if (door != null)
            {
                door.Status = normKind;
                _repo.UpsertDoor(door);
            }

            AccessRequestRecord? req = !string.IsNullOrWhiteSpace(requestId)
                ? _repo.GetAccessRequest(requestId.Trim())
                : _repo.GetAccessRequests(limit: 50).FirstOrDefault(r =>
                    (string.Equals(r.DoorId, doorIdOrCheckpoint, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(r.CheckpointName, doorIdOrCheckpoint, StringComparison.OrdinalIgnoreCase))
                    && (r.Status == "REQUEST_RECEIVED" || r.Status == "COMMAND_SENT" || r.Status == "DOOR_OPENED"));

            if (req is null)
            {
                return new DoorEventOutcome
                {
                    Accepted = true,
                    Message = $"Door '{doorIdOrCheckpoint}' updated to {normKind} (no active request)."
                };
            }

            ViolationRecord? violation = null;
            if (normKind == "OPENED")
            {
                req.OpenedAtUtc ??= ts;
                req.ExpiresAtUtc = ts.AddSeconds(Math.Clamp(accessWindowSeconds, 5, 3600));
                if (req.Status == "REQUEST_RECEIVED" || req.Status == "COMMAND_SENT") req.Status = "DOOR_OPENED";
            }
            else if (normKind == "CLOSED")
            {
                req.ClosedAtUtc = ts;
                if (req.VehicleCount == 0 && ts > req.ExpiresAtUtc && req.Status == "DOOR_OPENED")
                {
                    req.Status = "NO_VEHICLE";
                }
            }
            else if (normKind == "TIMEOUT")
            {
                req.Status = "DOOR_TIMEOUT";
                violation = new ViolationRecord
                {
                    RequestId = req.Id,
                    CheckpointName = req.CheckpointName,
                    Kind = "DOOR_TIMEOUT",
                    Severity = "HIGH",
                    ExpectedPlate = req.LicensePlate,
                    Details = $"Door '{doorIdOrCheckpoint}' reported TIMEOUT."
                };
                _repo.UpsertViolation(violation);
            }
            else if (normKind == "OFFLINE" || normKind == "FAILED")
            {
                req.Status = normKind == "OFFLINE" ? "DEVICE_OFFLINE" : "COMMAND_FAILED";
                violation = new ViolationRecord
                {
                    RequestId = req.Id,
                    CheckpointName = req.CheckpointName,
                    Kind = "DEVICE_FAILURE",
                    Severity = normKind == "OFFLINE" ? "CRITICAL" : "HIGH",
                    ExpectedPlate = req.LicensePlate,
                    Details = $"Door '{doorIdOrCheckpoint}' reported {normKind}."
                };
                _repo.UpsertViolation(violation);
            }

            _repo.UpsertAccessRequest(req);
            _repo.AddAuditLog("DOOR_EVENT_" + normKind, req.Id, $"Door={doorIdOrCheckpoint}");

            return new DoorEventOutcome
            {
                Accepted = true,
                Request = req,
                Violation = violation,
                Message = $"Door event {normKind} processed."
            };
        }

        public ViolationRecord? CorrelatePassage(PassageRecord passage)
        {
            if (passage is null) return null;

            if (passage.ResolvedDirection == TrafficDirection.Uncertain)
            {
                var vUnc = new ViolationRecord
                {
                    PassageId = passage.Id,
                    CameraId = passage.CameraId,
                    CheckpointName = passage.CheckpointName,
                    Kind = "UNCERTAIN_CORRELATION",
                    Severity = "MEDIUM",
                    ActualPlate = passage.RawPlate,
                    Details = $"Uncertain traffic direction '{passage.RawDirection}' at {passage.CheckpointName}."
                };
                _repo.UpsertViolation(vUnc);
                return vUnc;
            }

            if (passage.OccupancyDelta == 0)
            {
                return null; // deduplicated repeated frame
            }

            if (passage.ResolvedDirection == TrafficDirection.Exit)
            {
                return null; // exits do not require an entry authorization request
            }

            DateTime graceMin = passage.CapturedAtUtc.AddSeconds(-5);
            var candidates = _repo.GetAccessRequests(limit: 100)
                .Where(r => string.Equals(r.CheckpointName, passage.CheckpointName, StringComparison.OrdinalIgnoreCase)
                            && r.ClosedAtUtc is null
                            && (r.Status == "COMMAND_SENT" || r.Status == "DOOR_OPENED" || r.Status == "ACCESS_GRANTED" || r.Status == "PLATE_MISMATCH")
                            && r.ExpiresAtUtc >= graceMin)
                .OrderByDescending(r => r.RequestedAtUtc)
                .ToList();

            if (candidates.Count == 0)
            {
                var vUnauth = new ViolationRecord
                {
                    PassageId = passage.Id,
                    CameraId = passage.CameraId,
                    CheckpointName = passage.CheckpointName,
                    Kind = "UNAUTHORIZED_VEHICLE",
                    Severity = "CRITICAL",
                    ActualPlate = passage.RawPlate,
                    Details = $"Entry detected at {passage.CheckpointName} without an active authorized access request."
                };
                _repo.UpsertViolation(vUnauth);
                return vUnauth;
            }

            var req = candidates[0];
            req.VehicleCount += 1;

            if (req.VehicleCount > 1)
            {
                req.Status = "MULTIPLE_VEHICLES";
                _repo.UpsertAccessRequest(req);
                var vMulti = new ViolationRecord
                {
                    RequestId = req.Id,
                    PassageId = passage.Id,
                    CameraId = passage.CameraId,
                    CheckpointName = passage.CheckpointName,
                    Kind = "MULTIPLE_VEHICLES",
                    Severity = "HIGH",
                    ExpectedPlate = req.LicensePlate,
                    ActualPlate = passage.RawPlate,
                    Details = $"Vehicle #{req.VehicleCount} ({passage.RawPlate}) entered during single-vehicle session {req.Id}."
                };
                _repo.UpsertViolation(vMulti);
                return vMulti;
            }

            if (string.Equals(req.NormalizedPlate, passage.NormalizedPlate, StringComparison.Ordinal))
            {
                req.Status = "ACCESS_GRANTED";
                _repo.UpsertAccessRequest(req);
                return null;
            }

            req.Status = "PLATE_MISMATCH";
            _repo.UpsertAccessRequest(req);
            var vMismatch = new ViolationRecord
            {
                RequestId = req.Id,
                PassageId = passage.Id,
                CameraId = passage.CameraId,
                CheckpointName = passage.CheckpointName,
                Kind = "WRONG_PLATE",
                Severity = "HIGH",
                ExpectedPlate = req.LicensePlate,
                ActualPlate = passage.RawPlate,
                Details = $"Expected '{req.LicensePlate}' but camera read '{passage.RawPlate}'."
            };
            _repo.UpsertViolation(vMismatch);
            return vMismatch;
        }

        public int ExpireStaleRequests()
        {
            DateTime now = DateTime.UtcNow;
            var open = _repo.GetAccessRequests(limit: 300)
                .Where(r => (r.Status == "REQUEST_RECEIVED" || r.Status == "COMMAND_SENT" || r.Status == "DOOR_OPENED")
                            && r.ExpiresAtUtc < now)
                .ToList();

            int count = 0;
            foreach (var r in open)
            {
                r.Status = r.Status == "DOOR_OPENED" && r.VehicleCount == 0 ? "NO_VEHICLE" : "SESSION_EXPIRED";
                _repo.UpsertAccessRequest(r);
                count++;
            }
            return count;
        }

        private string ResolveCheckpointName(string checkpointOrDoorId, out string doorId)
        {
            string input = (checkpointOrDoorId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(input))
            {
                doorId = "gate-1";
                return "Main Gate";
            }
            var door = _repo.GetDoors().FirstOrDefault(d =>
                string.Equals(d.Id, input, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.CheckpointName, input, StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.Name, input, StringComparison.OrdinalIgnoreCase));
            if (door != null)
            {
                doorId = door.Id;
                return door.CheckpointName;
            }
            var cam = _repo.GetCameras().FirstOrDefault(c =>
                string.Equals(c.CheckpointName, input, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Id, input, StringComparison.OrdinalIgnoreCase));
            if (cam != null)
            {
                doorId = input;
                return cam.CheckpointName;
            }
            doorId = input;
            return input;
        }
    }
}
