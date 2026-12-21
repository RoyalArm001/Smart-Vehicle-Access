using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SmartVehicleAccess.Core.Hikvision;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Security;
using SmartVehicleAccess.Core.Storage;

namespace SmartVehicleAccess.Core.Services
{
    public sealed class ApiResponsePayload
    {
        public int StatusCode { get; init; } = 200;
        public string JsonBody { get; init; } = "{}";
        public string? ClientId { get; init; }
        public long LatencyMs { get; init; }
    }

    public sealed class ApiGatewayProcessor
    {
        private readonly LocalRepository _repo;
        private readonly ApiSecurityService _security;
        private readonly AccessCorrelationService _correlation;
        private readonly ParkingFlowService _parking;
        private readonly string _appVersion;

        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        public ApiGatewayProcessor(
            LocalRepository repo,
            ApiSecurityService security,
            AccessCorrelationService correlation,
            ParkingFlowService parking,
            string appVersion = "V1.9")
        {
            _repo = repo;
            _security = security;
            _correlation = correlation;
            _parking = parking;
            _appVersion = appVersion;
        }

        public ApiResponsePayload Handle(
            string method,
            string path,
            IReadOnlyDictionary<string, string> headers,
            byte[] bodyBytes,
            string remoteIp = "127.0.0.1")
        {
            var sw = Stopwatch.StartNew();
            string cleanPath = path.Split('?')[0].TrimEnd('/');
            if (string.IsNullOrEmpty(cleanPath)) cleanPath = "/";

            if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
                && cleanPath == "/api/v1/health")
            {
                var summary = _repo.GetParkingSummary();
                return LogAndReturn(method, cleanPath, null, 200, true, sw.ElapsedMilliseconds, "health", null, new
                {
                    ok = true,
                    status = "healthy",
                    version = _appVersion,
                    sqliteIntegrity = _repo.CheckIntegrity(),
                    summary
                });
            }

            ApiRole requiredRole = cleanPath switch
            {
                "/api/v1/access/request" => ApiRole.Integration,
                "/api/v1/doors/events" => ApiRole.Integration,
                "/api/v1/anpr/events" => ApiRole.AnprBridge,
                "/api/v1/dashboard" => ApiRole.ReadOnly,
                "/api/v1/access/requests" => ApiRole.ReadOnly,
                "/api/v1/violations" => ApiRole.ReadOnly,
                _ => ApiRole.ReadOnly
            };

            var auth = _security.AuthorizeRequest(method, cleanPath, headers, bodyBytes, remoteIp, requiredRole);
            if (!auth.Authorized)
            {
                if (auth.Client != null) _repo.UpdateApiClientUsage(auth.Client.Id, auth.HttpStatus);
                return LogAndReturn(method, cleanPath, auth.Client?.Id, auth.HttpStatus, false, sw.ElapsedMilliseconds,
                    null, auth.Reason, new { ok = false, error = auth.Reason });
            }

            string clientId = auth.Client!.Id;
            try
            {
                _correlation.ExpireStaleRequests();

                if (method.Equals("GET", StringComparison.OrdinalIgnoreCase))
                {
                    if (cleanPath == "/api/v1/dashboard")
                    {
                        var summary = _repo.GetParkingSummary();
                        var res = LogAndReturn(method, cleanPath, clientId, 200, true, sw.ElapsedMilliseconds, "dashboard", null,
                            new { ok = true, summary });
                        _repo.UpdateApiClientUsage(clientId, 200);
                        return res;
                    }
                    if (cleanPath == "/api/v1/access/requests")
                    {
                        var reqs = _repo.GetAccessRequests(limit: 100);
                        var res = LogAndReturn(method, cleanPath, clientId, 200, true, sw.ElapsedMilliseconds, $"count={reqs.Count}", null,
                            new { ok = true, requests = reqs });
                        _repo.UpdateApiClientUsage(clientId, 200);
                        return res;
                    }
                    if (cleanPath == "/api/v1/violations")
                    {
                        var viols = _repo.GetViolations(limit: 100);
                        var res = LogAndReturn(method, cleanPath, clientId, 200, true, sw.ElapsedMilliseconds, $"count={viols.Count}", null,
                            new { ok = true, violations = viols });
                        _repo.UpdateApiClientUsage(clientId, 200);
                        return res;
                    }
                    _repo.UpdateApiClientUsage(clientId, 404);
                    return LogAndReturn(method, cleanPath, clientId, 404, false, sw.ElapsedMilliseconds, null, "Endpoint not found",
                        new { ok = false, error = "Endpoint not found" });
                }

                if (!method.Equals("POST", StringComparison.OrdinalIgnoreCase))
                {
                    _repo.UpdateApiClientUsage(clientId, 405);
                    return LogAndReturn(method, cleanPath, clientId, 405, false, sw.ElapsedMilliseconds, null, "Method not allowed",
                        new { ok = false, error = "Method not allowed" });
                }

                string jsonText = Encoding.UTF8.GetString(bodyBytes);
                using JsonDocument bodyDoc = JsonDocument.Parse(jsonText);
                var root = bodyDoc.RootElement;

                if (cleanPath == "/api/v1/access/request")
                {
                    string reqId = root.GetProperty("requestId").GetString() ?? "";
                    string plate = root.GetProperty("licensePlate").GetString() ?? "";
                    string doorOrCp = root.TryGetProperty("doorId", out var dEl) ? dEl.GetString() ?? "" : "";
                    string cmd = root.TryGetProperty("command", out var cEl) ? cEl.GetString() ?? "OPEN" : "OPEN";
                    DateTime ts = root.TryGetProperty("timestamp", out var tEl) && DateTime.TryParse(tEl.GetString(), out var dt)
                        ? dt.ToUniversalTime()
                        : DateTime.UtcNow;
                    string? extUser = root.TryGetProperty("externalUserId", out var uEl) ? uEl.GetString() : null;
                    int win = root.TryGetProperty("windowSeconds", out var wEl) && wEl.TryGetInt32(out int wi) ? wi : 60;

                    var outcome = _correlation.SubmitAccessRequest(reqId, plate, doorOrCp, cmd, ts, win, extUser, $"API:{auth.Client.Name}");
                    int status = outcome.Conflict ? 409 : outcome.Accepted ? (outcome.Deduplicated ? 200 : 201) : 400;
                    _repo.UpdateApiClientUsage(clientId, status);
                    return LogAndReturn(method, cleanPath, clientId, status, outcome.Accepted, sw.ElapsedMilliseconds,
                        $"reqId={reqId} plate={plate}", outcome.Accepted ? null : outcome.Message,
                        new { ok = outcome.Accepted, deduplicated = outcome.Deduplicated, message = outcome.Message, request = outcome.Request });
                }

                if (cleanPath == "/api/v1/doors/events")
                {
                    string doorId = root.GetProperty("doorId").GetString() ?? "";
                    string kind = root.GetProperty("kind").GetString() ?? "";
                    string? reqId = root.TryGetProperty("requestId", out var rEl) ? rEl.GetString() : null;
                    DateTime ts = root.TryGetProperty("timestamp", out var tEl) && DateTime.TryParse(tEl.GetString(), out var dt)
                        ? dt.ToUniversalTime()
                        : DateTime.UtcNow;

                    var outcome = _correlation.ProcessDoorEvent(doorId, reqId, kind, ts);
                    int status = outcome.Accepted ? 200 : 400;
                    _repo.UpdateApiClientUsage(clientId, status);
                    return LogAndReturn(method, cleanPath, clientId, status, outcome.Accepted, sw.ElapsedMilliseconds,
                        $"doorId={doorId} kind={kind}", outcome.Accepted ? null : outcome.Message,
                        new { ok = outcome.Accepted, message = outcome.Message, request = outcome.Request, violation = outcome.Violation });
                }

                if (cleanPath == "/api/v1/anpr/events")
                {
                    string eventId = root.GetProperty("eventId").GetString() ?? "";
                    string cameraId = root.GetProperty("cameraId").GetString() ?? "";
                    string rawPlate = root.TryGetProperty("licensePlate", out var pEl) ? pEl.GetString() ?? "" : "";
                    string dirRaw = root.TryGetProperty("direction", out var dEl) ? dEl.GetString() ?? "" : "";
                    double conf = root.TryGetProperty("confidence", out var cfEl) && cfEl.TryGetDouble(out double dConf) ? dConf : 0.9;
                    DateTime captured = root.TryGetProperty("capturedAt", out var cEl) && DateTime.TryParse(cEl.GetString(), out var dt)
                        ? dt.ToUniversalTime()
                        : DateTime.UtcNow;

                    var cam = _repo.GetCamera(cameraId);
                    if (cam is null)
                    {
                        _repo.UpdateApiClientUsage(clientId, 404);
                        return LogAndReturn(method, cleanPath, clientId, 404, false, sw.ElapsedMilliseconds, null, $"Unknown cameraId '{cameraId}'",
                            new { ok = false, error = $"Unknown cameraId '{cameraId}'" });
                    }

                    if (!PlateNormalizer.TryNormalize(rawPlate, out string normPlate, out _))
                    {
                        var vUnreadable = new ViolationRecord
                        {
                            CameraId = cam.Id,
                            CheckpointName = cam.CheckpointName,
                            Kind = "UNREADABLE_PLATE",
                            Severity = "MEDIUM",
                            ActualPlate = rawPlate,
                            Details = $"Unreadable license plate received on camera {cam.Name} via API."
                        };
                        _repo.UpsertViolation(vUnreadable);
                        _repo.UpdateApiClientUsage(clientId, 201);
                        return LogAndReturn(method, cleanPath, clientId, 201, true, sw.ElapsedMilliseconds,
                            $"camera={cameraId} unreadable", null,
                            new { ok = true, unreadable = true, violation = vUnreadable });
                    }

                    var ingest = _parking.IngestAnprAlert(cam, new ParsedAnprAlert
                    {
                        DeviceEventId = eventId,
                        RawPlate = rawPlate,
                        NormalizedPlate = normPlate,
                        CapturedAtUtc = captured,
                        RawDirection = dirRaw,
                        Confidence = conf
                    });

                    ViolationRecord? corrViolation = ingest.CorrelationEvaluated
                        ? ingest.CorrelationViolation
                        : (ingest.Passage != null ? _correlation.CorrelatePassage(ingest.Passage) : null);

                    int status = ingest.WasDuplicate ? 200 : 201;
                    _repo.UpdateApiClientUsage(clientId, status);
                    return LogAndReturn(method, cleanPath, clientId, status, true, sw.ElapsedMilliseconds,
                        $"eventId={eventId} plate={normPlate} dup={ingest.WasDuplicate}", null,
                        new
                        {
                            ok = true,
                            deduplicated = ingest.WasDuplicate,
                            currentOccupancy = ingest.CurrentOccupancy,
                            passage = ingest.Passage,
                            violation = corrViolation
                        });
                }

                _repo.UpdateApiClientUsage(clientId, 404);
                return LogAndReturn(method, cleanPath, clientId, 404, false, sw.ElapsedMilliseconds, null, "Endpoint not found",
                    new { ok = false, error = "Endpoint not found" });
            }
            catch (Exception ex)
            {
                string safe = SensitiveDataRedactor.Redact(ex.Message);
                _repo.UpdateApiClientUsage(clientId, 400);
                return LogAndReturn(method, cleanPath, clientId, 400, false, sw.ElapsedMilliseconds, null, safe,
                    new { ok = false, error = safe });
            }
        }

        private ApiResponsePayload LogAndReturn(
            string method,
            string path,
            string? clientId,
            int statusCode,
            bool ok,
            long latencyMs,
            string? summary,
            string? err,
            object payload)
        {
            _repo.AddApiRequestLog(new ApiRequestLogRecord
            {
                Direction = "INBOUND",
                Method = method.ToUpperInvariant(),
                Path = path,
                ClientId = clientId,
                StatusCode = statusCode,
                Ok = ok,
                LatencyMs = latencyMs,
                Summary = summary,
                ErrorMessage = err
            });

            return new ApiResponsePayload
            {
                StatusCode = statusCode,
                ClientId = clientId,
                LatencyMs = latencyMs,
                JsonBody = JsonSerializer.Serialize(payload, JsonOpts)
            };
        }
    }

    /// <summary>
    /// Opt-in loopback-only (127.0.0.1) HTTP/1.1 listener using TcpListener.
    /// Never opens external ports, never modifies Windows Firewall, and requires no admin URLACL.
    /// </summary>
    public sealed class LoopbackApiServer : IDisposable
    {
        private readonly ApiGatewayProcessor _processor;
        private TcpListener? _listener;
        private CancellationTokenSource? _cts;

        public bool IsRunning => _listener != null;
        public int Port { get; private set; }
        public event Action<string>? ActivityLogged;

        public LoopbackApiServer(ApiGatewayProcessor processor)
        {
            _processor = processor;
        }

        public void Start(int port = 5085)
        {
            if (IsRunning) return;
            if (port != 0 && (port < 1024 || port > 65535))
                throw new ArgumentOutOfRangeException(nameof(port), "Use a non-privileged local port (1024..65535, or 0 for ephemeral).");

            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            _listener = listener;
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _cts = new CancellationTokenSource();

            _ = Task.Run(() => AcceptLoopAsync(listener, _cts.Token), _cts.Token);
            ActivityLogged?.Invoke($"Listening on http://127.0.0.1:{Port}");
        }

        public void Stop()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }
            if (_listener != null)
            {
                try { _listener.Stop(); } catch { }
                _listener = null;
            }
            ActivityLogged?.Invoke("Loopback listener stopped");
        }

        private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    TcpClient client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                    _ = Task.Run(() => HandleClientAsync(client, ct), ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    if (ct.IsCancellationRequested) break;
                }
            }
        }

        private async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
        {
            using (tcp)
            {
                tcp.ReceiveTimeout = 5000;
                tcp.SendTimeout = 5000;
                string remoteIp = ((IPEndPoint?)tcp.Client.RemoteEndPoint)?.Address.ToString() ?? "127.0.0.1";
                using NetworkStream stream = tcp.GetStream();

                var headerBytes = new MemoryStream();
                byte[] buf = new byte[4096];
                int headerEnd = -1;

                while (headerBytes.Length < 32768)
                {
                    int n = await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false);
                    if (n == 0) return;
                    headerBytes.Write(buf, 0, n);
                    byte[] arr = headerBytes.ToArray();
                    headerEnd = FindHeaderEnd(arr);
                    if (headerEnd >= 0)
                    {
                        await ProcessHttpRequestAsync(arr, headerEnd, stream, remoteIp, ct).ConfigureAwait(false);
                        return;
                    }
                }

                await WriteHttpResponseAsync(stream, 431, "{\"ok\":false,\"error\":\"Headers too large\"}", ct).ConfigureAwait(false);
            }
        }

        private async Task ProcessHttpRequestAsync(byte[] initialBuffer, int headerEnd, NetworkStream stream, string remoteIp, CancellationToken ct)
        {
            string headText = Encoding.ASCII.GetString(initialBuffer, 0, headerEnd);
            string[] lines = headText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0)
            {
                await WriteHttpResponseAsync(stream, 400, "{\"ok\":false,\"error\":\"Empty request\"}", ct).ConfigureAwait(false);
                return;
            }

            string[] reqLine = lines[0].Split(' ');
            if (reqLine.Length < 2)
            {
                await WriteHttpResponseAsync(stream, 400, "{\"ok\":false,\"error\":\"Malformed HTTP request line\"}", ct).ConfigureAwait(false);
                return;
            }

            string method = reqLine[0].Trim();
            string path = reqLine[1].Trim();
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int contentLength = 0;

            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;
                string k = lines[i].Substring(0, colon).Trim();
                string v = lines[i].Substring(colon + 1).Trim();
                headers[k] = v;
                if (string.Equals(k, "Content-Length", StringComparison.OrdinalIgnoreCase) && int.TryParse(v, out int cl))
                {
                    contentLength = cl;
                }
            }

            if (contentLength < 0 || contentLength > 1048576)
            {
                await WriteHttpResponseAsync(stream, 413, "{\"ok\":false,\"error\":\"Payload exceeds 1 MiB limit\"}", ct).ConfigureAwait(false);
                return;
            }

            int bodyOffset = headerEnd + 4;
            int alreadyReadBody = Math.Max(0, initialBuffer.Length - bodyOffset);
            byte[] body = new byte[contentLength];
            if (contentLength > 0)
            {
                int copyLen = Math.Min(alreadyReadBody, contentLength);
                if (copyLen > 0) Buffer.BlockCopy(initialBuffer, bodyOffset, body, 0, copyLen);
                int remaining = contentLength - copyLen;
                int offset = copyLen;
                while (remaining > 0)
                {
                    int n = await stream.ReadAsync(body, offset, remaining, ct).ConfigureAwait(false);
                    if (n == 0) break;
                    offset += n;
                    remaining -= n;
                }
            }

            ApiResponsePayload result = _processor.Handle(method, path, headers, body, remoteIp);
            ActivityLogged?.Invoke($"{method} {path} -> {result.StatusCode} ({result.LatencyMs}ms)");
            await WriteHttpResponseAsync(stream, result.StatusCode, result.JsonBody, ct).ConfigureAwait(false);
        }

        private static int FindHeaderEnd(byte[] arr)
        {
            for (int i = 0; i <= arr.Length - 4; i++)
            {
                if (arr[i] == '\r' && arr[i + 1] == '\n' && arr[i + 2] == '\r' && arr[i + 3] == '\n') return i;
            }
            return -1;
        }

        private static async Task WriteHttpResponseAsync(NetworkStream stream, int code, string json, CancellationToken ct)
        {
            string reason = code switch
            {
                200 => "OK",
                201 => "Created",
                400 => "Bad Request",
                401 => "Unauthorized",
                403 => "Forbidden",
                404 => "Not Found",
                405 => "Method Not Allowed",
                409 => "Conflict",
                413 => "Payload Too Large",
                429 => "Too Many Requests",
                _ => "Error"
            };

            byte[] bodyBytes = Encoding.UTF8.GetBytes(json);
            string header = $"HTTP/1.1 {code} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length, ct).ConfigureAwait(false);
            await stream.WriteAsync(bodyBytes, 0, bodyBytes.Length, ct).ConfigureAwait(false);
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
