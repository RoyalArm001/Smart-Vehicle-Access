using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Security;
using SmartVehicleAccess.Core.Services;
using SmartVehicleAccess.Core.Storage;

namespace SmartVehicleAccess.Core.Hikvision
{
    public sealed class ParsedAnprAlert
    {
        public string DeviceEventId { get; init; } = string.Empty;
        public string RawPlate { get; init; } = string.Empty;
        public string NormalizedPlate { get; init; } = string.Empty;
        public DateTime CapturedAtUtc { get; init; }
        public string RawDirection { get; init; } = string.Empty;
        public double Confidence { get; init; }
    }

    public static class AnprAlertParser
    {
        public static bool TryParseXmlAlert(string xmlText, out ParsedAnprAlert? alert)
        {
            alert = null;
            if (string.IsNullOrWhiteSpace(xmlText)) return false;

            try
            {
                var root = XElement.Parse(xmlText);
                string? Find(string name) =>
                    root.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();

                string? eventType = Find("eventType");
                string? rawPlate = Find("licensePlate") ?? Find("originalLicensePlate");

                if (string.IsNullOrWhiteSpace(rawPlate)
                    && !string.Equals(eventType, "ANPR", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (string.IsNullOrWhiteSpace(rawPlate)) return false;
                if (!PlateNormalizer.TryNormalize(rawPlate, out string norm, out _)) return false;

                DateTime capturedUtc = DateTime.UtcNow;
                string? dateStr = Find("dateTime");
                if (!string.IsNullOrWhiteSpace(dateStr) && DateTime.TryParse(dateStr, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                {
                    capturedUtc = dt.Kind == DateTimeKind.Utc ? dt : dt.ToUniversalTime();
                }

                string rawDirection = Find("direction") ?? Find("vehicleDirection") ?? string.Empty;
                string? uuid = Find("UUID") ?? Find("eventId") ?? Find("id");
                if (string.IsNullOrWhiteSpace(uuid))
                {
                    // Deterministic fallback only when device omitted UUID
                    uuid = $"{capturedUtc:yyyyMMddHHmmssfff}-{norm}-{rawDirection}";
                }

                double confidence = 0;
                string? confStr = Find("confidenceLevel") ?? Find("confidence");
                if (!string.IsNullOrWhiteSpace(confStr) && double.TryParse(confStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double c))
                {
                    confidence = c > 1.0 ? Math.Clamp(c / 100.0, 0, 1) : Math.Clamp(c, 0, 1);
                }

                alert = new ParsedAnprAlert
                {
                    DeviceEventId = uuid,
                    RawPlate = rawPlate,
                    NormalizedPlate = norm,
                    CapturedAtUtc = capturedUtc,
                    RawDirection = rawDirection,
                    Confidence = confidence
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static IEnumerable<string> ExtractXmlBlocksFromStreamBuffer(StringBuilder buffer)
        {
            var results = new List<string>();
            while (true)
            {
                string current = buffer.ToString();
                int start = current.IndexOf("<EventNotificationAlert", StringComparison.OrdinalIgnoreCase);
                if (start < 0)
                {
                    if (buffer.Length > 16384)
                    {
                        buffer.Remove(0, buffer.Length - 1024);
                    }
                    break;
                }

                int end = current.IndexOf("</EventNotificationAlert>", start, StringComparison.OrdinalIgnoreCase);
                if (end < 0)
                {
                    if (start > 0) buffer.Remove(0, start);
                    break;
                }

                int closeLen = "</EventNotificationAlert>".Length;
                string block = current.Substring(start, (end + closeLen) - start);
                results.Add(block);
                buffer.Remove(0, end + closeLen);
            }
            return results;
        }
    }

    public sealed class AnprStreamMonitor : IDisposable
    {
        private readonly LocalRepository _repo;
        private readonly ICredentialStore _creds;
        private readonly IHikvisionHttpClientFactory _httpFactory;
        private readonly IHikvisionIsapiService _isapi;
        private readonly ParkingFlowService _parking;
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _workers = new ConcurrentDictionary<string, CancellationTokenSource>();

        public event Action<string, string>? StatusChanged;

        public AnprStreamMonitor(
            LocalRepository repo,
            ICredentialStore creds,
            ParkingFlowService parking,
            IHikvisionIsapiService isapi,
            IHikvisionHttpClientFactory? httpFactory = null)
        {
            _repo = repo;
            _creds = creds;
            _parking = parking;
            _isapi = isapi;
            _httpFactory = httpFactory ?? new DefaultHikvisionHttpClientFactory();
        }

        public bool IsRunning(string cameraId) => _workers.ContainsKey(cameraId);

        public void StartCameraStream(string cameraId)
        {
            if (_workers.ContainsKey(cameraId)) return;
            var cts = new CancellationTokenSource();
            if (!_workers.TryAdd(cameraId, cts))
            {
                cts.Dispose();
                return;
            }

            _ = Task.Run(() => RunCameraStreamLoopAsync(cameraId, cts.Token), cts.Token);
        }

        public void StopCameraStream(string cameraId)
        {
            if (_workers.TryRemove(cameraId, out var cts))
            {
                cts.Cancel();
                cts.Dispose();
                StatusChanged?.Invoke(cameraId, "Stream stopped");
            }
        }

        public void StopAll()
        {
            foreach (string id in _workers.Keys.ToArray())
            {
                StopCameraStream(id);
            }
        }

        private async Task RunCameraStreamLoopAsync(string cameraId, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                CameraConfig? camera = _repo.GetCamera(cameraId);
                if (camera is null) break;

                string? password = _creds.GetCameraPassword(cameraId);
                if (string.IsNullOrEmpty(password))
                {
                    StatusChanged?.Invoke(cameraId, "Missing DPAPI credentials");
                    break;
                }

                try
                {
                    var inspect = await _isapi.ConnectAndInspectAsync(camera, password, ct).ConfigureAwait(false);
                    if (!inspect.Success || inspect.Profile is null)
                    {
                        _repo.StartOutage(camera.Id, camera.Name, inspect.Message);
                        camera.ConnectionStatus = "Offline";
                        camera.LastDisconnectedAtUtc = DateTime.UtcNow;
                        camera.LastError = inspect.Message;
                        _repo.UpsertCamera(camera);
                        StatusChanged?.Invoke(cameraId, inspect.Message);
                        await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                        continue;
                    }

                    if (inspect.Profile.AnprDelivery != AnprDeliveryMode.AlertStreamPullOverHttps
                        || string.IsNullOrEmpty(inspect.Profile.AlertStreamEndpoint))
                    {
                        string reason = inspect.Profile.AnprUnsupportedReason?.Reason
                            ?? "Camera does not support pull alertStream over HTTPS.";
                        StatusChanged?.Invoke(cameraId, reason);
                        break;
                    }

                    _repo.EndOpenOutages(camera.Id);
                    camera.ConnectionStatus = "Connected";
                    camera.LastConnectedAtUtc = DateTime.UtcNow;
                    camera.LastError = null;
                    _repo.UpsertCamera(camera);
                    StatusChanged?.Invoke(cameraId, "Listening to HTTPS ANPR alertStream");

                    Uri baseUri = HikvisionIsapiService.BuildBaseUri(camera.Host, camera.HttpsPort);
                    using HttpClient client = _httpFactory.CreateClient(
                        baseUri, camera.Username, password, camera.PinnedCertThumbprint,
                        Timeout.InfiniteTimeSpan);

                    using var req = new HttpRequestMessage(HttpMethod.Get, inspect.Profile.AlertStreamEndpoint);
                    using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                    resp.EnsureSuccessStatusCode();

                    using Stream stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    var buffer = new StringBuilder();
                    char[] chunk = new char[4096];

                    while (!ct.IsCancellationRequested)
                    {
                        int read = await reader.ReadAsync(chunk, 0, chunk.Length).ConfigureAwait(false);
                        if (read == 0) throw new IOException("Camera alertStream closed by remote host.");

                        buffer.Append(chunk, 0, read);
                        foreach (string block in AnprAlertParser.ExtractXmlBlocksFromStreamBuffer(buffer))
                        {
                            if (AnprAlertParser.TryParseXmlAlert(block, out var alert) && alert != null)
                            {
                                _parking.IngestAnprAlert(camera, alert);
                                StatusChanged?.Invoke(cameraId, $"ANPR: {alert.RawPlate} ({alert.CapturedAtUtc:HH:mm:ss})");
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    string safeMsg = SensitiveDataRedactor.Redact(ex.Message, password);
                    _repo.StartOutage(camera.Id, camera.Name, safeMsg);
                    camera.ConnectionStatus = "Disconnected";
                    camera.LastDisconnectedAtUtc = DateTime.UtcNow;
                    camera.LastError = safeMsg;
                    _repo.UpsertCamera(camera);
                    StatusChanged?.Invoke(cameraId, "Disconnected: " + safeMsg);

                    try { await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                }
            }
        }

        public void Dispose()
        {
            StopAll();
        }
    }
}
