using System;
using System.Collections.Generic;
using System.Linq;
using SmartVehicleAccess.Core.Hikvision;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Storage;

namespace SmartVehicleAccess.Core.Services
{
    public sealed class PassageIngestionResult
    {
        public bool Accepted { get; init; }
        public bool WasDuplicate { get; init; }
        public bool WasLate { get; init; }
        public PassageRecord? Passage { get; init; }
        public int CurrentOccupancy { get; init; }
        public bool CorrelationEvaluated { get; init; }
        public ViolationRecord? CorrelationViolation { get; init; }
    }

    public sealed class ParkingFlowService
    {
        private readonly LocalRepository _repo;
        private readonly AccessCorrelationService? _correlation;

        public ParkingFlowService(LocalRepository repo, AccessCorrelationService? correlation = null)
        {
            _repo = repo;
            _correlation = correlation;
        }

        public static TrafficDirection ResolveDirection(CameraConfig camera, string? rawDirection)
        {
            switch (camera.DirectionMode)
            {
                case CameraDirectionMode.EntryOnly:
                    return TrafficDirection.Entry;
                case CameraDirectionMode.ExitOnly:
                    return TrafficDirection.Exit;
                case CameraDirectionMode.Bidirectional:
                    if (string.IsNullOrWhiteSpace(rawDirection))
                    {
                        return TrafficDirection.Uncertain;
                    }
                    string token = rawDirection.Trim().ToLowerInvariant();
                    var entryTokens = SplitTokens(camera.EntryDirectionTokens);
                    var exitTokens = SplitTokens(camera.ExitDirectionTokens);

                    bool matchesEntry = entryTokens.Contains(token);
                    bool matchesExit = exitTokens.Contains(token);

                    if (matchesEntry && !matchesExit) return TrafficDirection.Entry;
                    if (matchesExit && !matchesEntry) return TrafficDirection.Exit;
                    return TrafficDirection.Uncertain;
                default:
                    return TrafficDirection.Uncertain;
            }
        }

        private static HashSet<string> SplitTokens(string? csv)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(csv)) return set;
            foreach (string part in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!string.IsNullOrWhiteSpace(part)) set.Add(part);
            }
            return set;
        }

        public PassageIngestionResult IngestAnprAlert(CameraConfig camera, ParsedAnprAlert alert)
        {
            if (camera is null) throw new ArgumentNullException(nameof(camera));
            if (alert is null) throw new ArgumentNullException(nameof(alert));

            DateTime receivedUtc = DateTime.UtcNow;
            var settings = _repo.GetSettings();

            var result = _repo.Database.RunInTransaction(db =>
            {
                // 1. Strict idempotency by (camera_id, device_event_id)
                var existing = db.Query(
                    "SELECT * FROM anpr_passages WHERE camera_id=?1 AND device_event_id=?2 LIMIT 1;",
                    camera.Id, alert.DeviceEventId);

                if (existing.Count > 0)
                {
                    int curOcc = db.QueryScalar<int>("SELECT current_occupancy FROM parking_state WHERE id=1;");
                    return new PassageIngestionResult
                    {
                        Accepted = false,
                        WasDuplicate = true,
                        WasLate = false,
                        CurrentOccupancy = Math.Max(0, curOcc)
                    };
                }

                // 2. Check if this event arrived out-of-order / delayed relative to latest stored event for camera
                var latestRow = db.Query(
                    "SELECT captured_at_utc FROM anpr_passages WHERE camera_id=?1 ORDER BY captured_at_utc DESC LIMIT 1;",
                    camera.Id);
                bool isLate = false;
                if (latestRow.Count > 0)
                {
                    DateTime latestCaptured = latestRow[0].GetDateTimeUtc("captured_at_utc");
                    if (alert.CapturedAtUtc < latestCaptured.AddSeconds(-settings.LateArrivalGraceSeconds))
                    {
                        isLate = true;
                    }
                }

                // 3. Resolve direction
                TrafficDirection resolved = ResolveDirection(camera, alert.RawDirection);
                int delta = resolved switch
                {
                    TrafficDirection.Entry => 1,
                    TrafficDirection.Exit => -1,
                    _ => 0
                };

                string? notes = null;

                // 4. Short-window plate deduplication (for cameras sending two different UUIDs for same vehicle frame)
                if (settings.DedupWindowSeconds > 0 && delta != 0)
                {
                    DateTime minTime = alert.CapturedAtUtc.AddSeconds(-settings.DedupWindowSeconds);
                    DateTime maxTime = alert.CapturedAtUtc.AddSeconds(settings.DedupWindowSeconds);
                    var recentSame = db.Query(
                        @"SELECT id FROM anpr_passages
                          WHERE camera_id=?1 AND normalized_plate=?2 AND resolved_direction=?3
                            AND occupancy_delta != 0
                            AND captured_at_utc >= ?4 AND captured_at_utc <= ?5
                          LIMIT 1;",
                        camera.Id, alert.NormalizedPlate, (int)resolved, minTime, maxTime);

                    if (recentSame.Count > 0)
                    {
                        delta = 0;
                        isLate = true;
                        notes = $"Within {settings.DedupWindowSeconds}s dedup window of {recentSame[0].GetString("id")}; occupancy unchanged.";
                    }
                }

                if (resolved == TrafficDirection.Uncertain)
                {
                    notes = string.IsNullOrEmpty(notes)
                        ? $"Uncertain direction ('{alert.RawDirection}'); occupancy unchanged."
                        : notes;
                }
                else if (isLate && string.IsNullOrEmpty(notes))
                {
                    notes = "Delayed/out-of-order camera event.";
                }

                var passage = new PassageRecord
                {
                    Id = Guid.NewGuid().ToString("N"),
                    CameraId = camera.Id,
                    CameraName = camera.Name,
                    CheckpointName = camera.CheckpointName,
                    DeviceEventId = alert.DeviceEventId,
                    RawPlate = alert.RawPlate,
                    NormalizedPlate = alert.NormalizedPlate,
                    CapturedAtUtc = alert.CapturedAtUtc,
                    ReceivedAtUtc = receivedUtc,
                    RawDirection = alert.RawDirection,
                    ResolvedDirection = resolved,
                    OccupancyDelta = delta,
                    IsLate = isLate,
                    Confidence = alert.Confidence,
                    Notes = notes
                };

                db.Execute(
                    @"INSERT INTO anpr_passages(
                        id, camera_id, camera_name, checkpoint_name, device_event_id,
                        raw_plate, normalized_plate, captured_at_utc, received_at_utc,
                        raw_direction, resolved_direction, occupancy_delta, is_late, confidence, notes)
                      VALUES (?1, ?2, ?3, ?4, ?5, ?6, ?7, ?8, ?9, ?10, ?11, ?12, ?13, ?14, ?15);",
                    passage.Id, passage.CameraId, passage.CameraName, passage.CheckpointName,
                    passage.DeviceEventId, passage.RawPlate, passage.NormalizedPlate,
                    passage.CapturedAtUtc, passage.ReceivedAtUtc, passage.RawDirection,
                    (int)passage.ResolvedDirection, passage.OccupancyDelta,
                    passage.IsLate ? 1 : 0, passage.Confidence, passage.Notes);

                int currentOcc = db.QueryScalar<int>("SELECT current_occupancy FROM parking_state WHERE id=1;");
                int nextOcc = Math.Max(0, currentOcc + delta);
                if (delta != 0)
                {
                    db.Execute(
                        "UPDATE parking_state SET current_occupancy=?1, updated_at_utc=?2 WHERE id=1;",
                        nextOcc, receivedUtc);
                }

                return new PassageIngestionResult
                {
                    Accepted = true,
                    WasDuplicate = false,
                    WasLate = isLate,
                    Passage = passage,
                    CurrentOccupancy = nextOcc
                };
            });

            if (result.Accepted && result.Passage != null && _correlation != null)
            {
                ViolationRecord? violation = _correlation.CorrelatePassage(result.Passage);
                return new PassageIngestionResult
                {
                    Accepted = result.Accepted,
                    WasDuplicate = result.WasDuplicate,
                    WasLate = result.WasLate,
                    Passage = result.Passage,
                    CurrentOccupancy = result.CurrentOccupancy,
                    CorrelationEvaluated = true,
                    CorrelationViolation = violation
                };
            }

            return result;
        }
    }
}
