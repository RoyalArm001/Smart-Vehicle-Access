using System;
using System.Threading;
using System.Threading.Tasks;
using SmartVehicleAccess.Core.Hikvision;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Security;
using SmartVehicleAccess.Core.Storage;

namespace SmartVehicleAccess.Core.Services
{
    public sealed class CameraManagementService
    {
        private readonly LocalRepository _repo;
        private readonly ICredentialStore _creds;
        private readonly IHikvisionIsapiService _isapi;

        public CameraManagementService(
            LocalRepository repo,
            ICredentialStore creds,
            IHikvisionIsapiService isapi)
        {
            _repo = repo;
            _creds = creds;
            _isapi = isapi;
        }

        public void SaveCamera(CameraConfig camera, string? newPassword)
        {
            if (string.IsNullOrWhiteSpace(camera.Name)) throw new ArgumentException("Camera name is required.");
            if (string.IsNullOrWhiteSpace(camera.Host)) throw new ArgumentException("Camera host/IP is required.");
            if (camera.HttpsPort < 1 || camera.HttpsPort > 65535) throw new ArgumentOutOfRangeException(nameof(camera.HttpsPort));
            if (string.IsNullOrWhiteSpace(camera.CheckpointName)) throw new ArgumentException("Checkpoint name is required.");

            _repo.UpsertCamera(camera);
            if (!string.IsNullOrEmpty(newPassword))
            {
                _creds.SetCameraPassword(camera.Id, newPassword);
            }
            _repo.AddAuditLog("CAMERA_SAVED", camera.Id, $"Name={camera.Name}; Host={camera.Host}:{camera.HttpsPort}; Checkpoint={camera.CheckpointName}; Direction={camera.DirectionMode}");
        }

        public void DeleteCamera(string cameraId)
        {
            _creds.DeleteCameraPassword(cameraId);
            _repo.DeleteCamera(cameraId);
            _repo.AddAuditLog("CAMERA_DELETED", cameraId);
        }

        public async Task<CameraConnectResult> ConnectCameraAsync(
            CameraConfig camera,
            string? transientPassword = null,
            bool persistPasswordIfConnected = true,
            CancellationToken ct = default)
        {
            string? effectivePassword = !string.IsNullOrEmpty(transientPassword)
                ? transientPassword
                : _creds.GetCameraPassword(camera.Id);

            if (string.IsNullOrEmpty(effectivePassword))
            {
                return new CameraConnectResult
                {
                    Success = false,
                    Message = "Enter password (no stored DPAPI credential found for this camera)."
                };
            }

            CameraConnectResult result = await _isapi.ConnectAndInspectAsync(camera, effectivePassword, ct).ConfigureAwait(false);
            if (result.Success && result.Profile != null)
            {
                camera.Model = result.Model;
                camera.FirmwareVersion = result.FirmwareVersion;
                camera.SerialNumber = result.SerialNumber;
                camera.AppliedProfileId = result.Profile.ProfileId;
                camera.AppliedDocRef = result.Profile.DocumentedSpecification;
                camera.ConnectionStatus = "Connected";
                camera.LastConnectedAtUtc = result.ConnectedAtUtc ?? DateTime.UtcNow;
                camera.LastError = null;
                _repo.UpsertCamera(camera);
                _repo.EndOpenOutages(camera.Id);

                if (persistPasswordIfConnected && !string.IsNullOrEmpty(transientPassword))
                {
                    _creds.SetCameraPassword(camera.Id, transientPassword);
                }

                _repo.AddAuditLog(
                    "CAMERA_CONNECTED",
                    camera.Id,
                    $"Model={camera.Model}; FW={camera.FirmwareVersion}; Profile={camera.AppliedProfileId}");
            }
            else
            {
                camera.ConnectionStatus = "Error";
                camera.LastDisconnectedAtUtc = DateTime.UtcNow;
                camera.LastError = SensitiveDataRedactor.Redact(result.Message, effectivePassword);
                _repo.UpsertCamera(camera);
                _repo.StartOutage(camera.Id, camera.Name, camera.LastError);
                _repo.AddAuditLog("CAMERA_CONNECT_FAILED", camera.Id, camera.LastError);
            }

            return result;
        }
    }
}
