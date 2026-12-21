using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using SmartVehicleAccess.Core.Models;

namespace SmartVehicleAccess.Core.Hikvision
{
    public sealed class CameraConnectResult
    {
        public bool Success { get; init; }
        public string Message { get; init; } = string.Empty;
        public string? Model { get; init; }
        public string? FirmwareVersion { get; init; }
        public string? SerialNumber { get; init; }
        public string? ObservedCertSha256 { get; init; }
        public HikvisionDeviceProfile? Profile { get; init; }
        public CameraCapabilitiesSnapshot? Capabilities { get; init; }
        public DateTime? ConnectedAtUtc { get; init; }
    }

    public sealed class CameraPlateListResult
    {
        public bool Success { get; init; }
        public bool IsSupported { get; init; }
        public List<CameraPlateEntry> Entries { get; init; } = new List<CameraPlateEntry>();
        public int PagesRead { get; init; }
        public string? ErrorMessage { get; init; }
        public UnsupportedOperationDiagnostic? Unsupported { get; init; }
    }

    public sealed class CameraPlateEntry
    {
        public string RawPlate { get; init; } = string.Empty;
        public string NormalizedPlate { get; init; } = string.Empty;
        public string ListType { get; init; } = "whiteList";
        public string? RecordId { get; init; }
    }

    public sealed class CameraWriteResult
    {
        public bool Success { get; init; }
        public bool IsSupported { get; init; }
        public bool IsUncertainConnectionDrop { get; init; }
        public string? ErrorMessage { get; init; }
        public UnsupportedOperationDiagnostic? Unsupported { get; init; }
    }

    public interface IHikvisionIsapiService
    {
        Task<CameraConnectResult> ConnectAndInspectAsync(CameraConfig camera, string password, CancellationToken ct = default);
        Task<CameraPlateListResult> ReadPlateListAsync(CameraConfig camera, string password, string listType, CancellationToken ct = default);
        Task<CameraWriteResult> AddSinglePlateRecordAsync(CameraConfig camera, string password, string rawPlate, string normalizedPlate, CancellationToken ct = default);
        Task<HikvisionDeviceProfile> ResolveProfileAsync(CameraConfig camera, string password, CancellationToken ct = default);
    }

    public sealed class HikvisionIsapiService : IHikvisionIsapiService
    {
        private readonly IHikvisionHttpClientFactory _httpFactory;

        public HikvisionIsapiService(IHikvisionHttpClientFactory? httpFactory = null)
        {
            _httpFactory = httpFactory ?? new DefaultHikvisionHttpClientFactory();
        }

        public static Uri BuildBaseUri(string host, int port)
        {
            if (string.IsNullOrWhiteSpace(host)) throw new ArgumentException("Camera host/IP is required.", nameof(host));
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port), "HTTPS port must be between 1 and 65535.");
            return new UriBuilder(Uri.UriSchemeHttps, host.Trim(), port).Uri;
        }

        public async Task<CameraConnectResult> ConnectAndInspectAsync(CameraConfig camera, string password, CancellationToken ct = default)
        {
            string? observedCert = null;
            try
            {
                Uri baseUri = BuildBaseUri(camera.Host, camera.HttpsPort);
                using HttpClient client = _httpFactory.CreateClient(
                    baseUri, camera.Username, password, camera.PinnedCertThumbprint,
                    TimeSpan.FromSeconds(10), cert => observedCert = cert);

                using HttpResponseMessage infoResp = await client.GetAsync("/ISAPI/System/deviceInfo", ct).ConfigureAwait(false);
                if (infoResp.StatusCode == HttpStatusCode.Unauthorized)
                {
                    return new CameraConnectResult
                    {
                        Success = false,
                        ObservedCertSha256 = observedCert,
                        Message = "Authentication failed (HTTP 401). Verify username and password."
                    };
                }
                infoResp.EnsureSuccessStatusCode();

                string infoXml = await infoResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                XElement infoEl = XElement.Parse(infoXml);
                if (!string.Equals(infoEl.Name.LocalName, "DeviceInfo", StringComparison.OrdinalIgnoreCase))
                {
                    return new CameraConnectResult
                    {
                        Success = false,
                        ObservedCertSha256 = observedCert,
                        Message = "Unexpected XML payload from /ISAPI/System/deviceInfo (expected DeviceInfo)."
                    };
                }

                string? sysCaps = await TryGetOptionalStringAsync(client, "/ISAPI/System/capabilities", ct).ConfigureAwait(false);
                string? trafficCaps = await TryGetOptionalStringAsync(client, "/ISAPI/Traffic/capabilities", ct).ConfigureAwait(false);
                string? itcCaps = await TryGetOptionalStringAsync(client, "/ISAPI/ITC/capabilities", ct).ConfigureAwait(false);
                string? eventCaps = await TryGetOptionalStringAsync(client, "/ISAPI/Event/capabilities", ct).ConfigureAwait(false);

                var snapshot = CameraCapabilitiesSnapshot.FromResponses(infoEl, sysCaps, trafficCaps, itcCaps, eventCaps);
                var profile = HikvisionProfileRegistry.Resolve(snapshot);
                DateTime connectedUtc = DateTime.UtcNow;

                return new CameraConnectResult
                {
                    Success = true,
                    Message = $"Connected · {snapshot.Model ?? "Unknown model"} · FW {snapshot.FirmwareVersion ?? "Unknown"}",
                    Model = snapshot.Model,
                    FirmwareVersion = snapshot.FirmwareVersion,
                    SerialNumber = snapshot.SerialNumber,
                    ObservedCertSha256 = observedCert,
                    Profile = profile,
                    Capabilities = snapshot,
                    ConnectedAtUtc = connectedUtc
                };
            }
            catch (Exception ex) when (IsCertificateFailure(ex))
            {
                string thumbInfo = observedCert is null ? "" : $" Observed SHA-256: {observedCert}";
                return new CameraConnectResult
                {
                    Success = false,
                    ObservedCertSha256 = observedCert,
                    Message = $"HTTPS certificate validation failed.{thumbInfo}"
                };
            }
            catch (Exception ex)
            {
                return new CameraConnectResult
                {
                    Success = false,
                    ObservedCertSha256 = observedCert,
                    Message = SensitiveDataRedactor.Redact(ex.Message, password)
                };
            }
        }

        public async Task<HikvisionDeviceProfile> ResolveProfileAsync(CameraConfig camera, string password, CancellationToken ct = default)
        {
            var res = await ConnectAndInspectAsync(camera, password, ct).ConfigureAwait(false);
            if (!res.Success || res.Profile is null)
            {
                throw new InvalidOperationException(res.Message);
            }
            return res.Profile;
        }

        public async Task<CameraPlateListResult> ReadPlateListAsync(
            CameraConfig camera,
            string password,
            string listType,
            CancellationToken ct = default)
        {
            try
            {
                var connect = await ConnectAndInspectAsync(camera, password, ct).ConfigureAwait(false);
                if (!connect.Success || connect.Profile is null)
                {
                    return new CameraPlateListResult
                    {
                        Success = false,
                        IsSupported = true,
                        ErrorMessage = connect.Message
                    };
                }

                var profile = connect.Profile;
                if (!profile.SupportsAllowlistRead || string.IsNullOrEmpty(profile.ListSearchEndpoint))
                {
                    return new CameraPlateListResult
                    {
                        Success = false,
                        IsSupported = false,
                        Unsupported = profile.ListUnsupportedReason,
                        ErrorMessage = profile.ListUnsupportedReason?.Reason ?? "List reading is not supported on this device profile."
                    };
                }

                Uri baseUri = BuildBaseUri(camera.Host, camera.HttpsPort);
                using HttpClient client = _httpFactory.CreateClient(
                    baseUri, camera.Username, password, camera.PinnedCertThumbprint,
                    TimeSpan.FromSeconds(15));

                var collected = new List<CameraPlateEntry>();
                string searchId = Guid.NewGuid().ToString("N");
                int position = 0;
                const int pageSize = 50;
                int pagesRead = 0;
                const int maxPages = 200;

                while (pagesRead < maxPages)
                {
                    string bodyXml = BuildSearchXml(profile.PayloadStyle, searchId, position, pageSize, listType);
                    using var content = new StringContent(bodyXml, Encoding.UTF8, "application/xml");
                    using var resp = await client.PostAsync(profile.ListSearchEndpoint, content, ct).ConfigureAwait(false);

                    if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.NotImplemented || resp.StatusCode == HttpStatusCode.MethodNotAllowed)
                    {
                        return new CameraPlateListResult
                        {
                            Success = false,
                            IsSupported = false,
                            ErrorMessage = $"Endpoint {profile.ListSearchEndpoint} returned HTTP {(int)resp.StatusCode}.",
                            Unsupported = new UnsupportedOperationDiagnostic
                            {
                                Operation = $"Read {listType}",
                                Reason = $"Camera returned HTTP {(int)resp.StatusCode} for {profile.ListSearchEndpoint}.",
                                RequiredDataToAddSupport = $"Capture /ISAPI/Traffic/capabilities and ISAPI documentation for model '{connect.Model}' firmware '{connect.FirmwareVersion}'."
                            }
                        };
                    }

                    resp.EnsureSuccessStatusCode();
                    string xml = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    pagesRead++;

                    var page = ParsePlateListPage(xml, listType);
                    collected.AddRange(page.Entries);

                    if (!page.HasMore || page.Entries.Count == 0 || collected.Count >= page.TotalMatches)
                    {
                        break;
                    }

                    position += page.Entries.Count;
                }

                return new CameraPlateListResult
                {
                    Success = true,
                    IsSupported = true,
                    Entries = collected,
                    PagesRead = pagesRead
                };
            }
            catch (Exception ex)
            {
                return new CameraPlateListResult
                {
                    Success = false,
                    IsSupported = true,
                    ErrorMessage = SensitiveDataRedactor.Redact(ex.Message, password)
                };
            }
        }

        public async Task<CameraWriteResult> AddSinglePlateRecordAsync(
            CameraConfig camera,
            string password,
            string rawPlate,
            string normalizedPlate,
            CancellationToken ct = default)
        {
            try
            {
                var connect = await ConnectAndInspectAsync(camera, password, ct).ConfigureAwait(false);
                if (!connect.Success || connect.Profile is null)
                {
                    return new CameraWriteResult
                    {
                        Success = false,
                        IsSupported = true,
                        IsUncertainConnectionDrop = true,
                        ErrorMessage = connect.Message
                    };
                }

                var profile = connect.Profile;
                if (!profile.SupportsSingleRecordWrite || string.IsNullOrEmpty(profile.SingleRecordAddEndpoint))
                {
                    return new CameraWriteResult
                    {
                        Success = false,
                        IsSupported = false,
                        Unsupported = profile.ListUnsupportedReason,
                        ErrorMessage = profile.ListUnsupportedReason?.Reason ?? "Single-record plate add is not supported on this profile."
                    };
                }

                Uri baseUri = BuildBaseUri(camera.Host, camera.HttpsPort);
                using HttpClient client = _httpFactory.CreateClient(
                    baseUri, camera.Username, password, camera.PinnedCertThumbprint,
                    TimeSpan.FromSeconds(12));

                string recordId = Guid.NewGuid().ToString("N")[..16];
                string payload = BuildSingleRecordAddXml(profile.PayloadStyle, recordId, rawPlate, normalizedPlate, "whiteList");

                using var req = new HttpRequestMessage(
                    string.Equals(profile.SingleRecordHttpMethod, "PUT", StringComparison.OrdinalIgnoreCase)
                        ? HttpMethod.Put
                        : HttpMethod.Post,
                    profile.SingleRecordAddEndpoint)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/xml")
                };

                using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.NotImplemented || resp.StatusCode == HttpStatusCode.MethodNotAllowed)
                {
                    return new CameraWriteResult
                    {
                        Success = false,
                        IsSupported = false,
                        ErrorMessage = $"Endpoint {profile.SingleRecordAddEndpoint} returned HTTP {(int)resp.StatusCode}.",
                        Unsupported = new UnsupportedOperationDiagnostic
                        {
                            Operation = "Add Single Allowlist Record",
                            Reason = $"Single-record endpoint {profile.SingleRecordAddEndpoint} is unsupported (HTTP {(int)resp.StatusCode}) on firmware '{connect.FirmwareVersion}'.",
                            RequiredDataToAddSupport = $"Provide the official ISAPI single-record endpoint and XML/JSON schema for model '{connect.Model}'."
                        }
                    };
                }

                resp.EnsureSuccessStatusCode();
                string respText = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (respText.TrimStart().StartsWith("{", StringComparison.Ordinal))
                {
                    using var jDoc = JsonDocument.Parse(respText);
                    if (jDoc.RootElement.TryGetProperty("statusCode", out var scEl) && scEl.TryGetInt32(out int sc) && sc != 1)
                    {
                        string statusMsg = jDoc.RootElement.TryGetProperty("statusString", out var sm) ? sm.GetString() ?? "" : "";
                        return new CameraWriteResult
                        {
                            Success = false,
                            IsSupported = true,
                            ErrorMessage = $"Camera rejected record: statusCode={sc} ({statusMsg})."
                        };
                    }
                }
                else if (respText.Contains("<statusCode>", StringComparison.OrdinalIgnoreCase))
                {
                    var doc = XElement.Parse(respText);
                    string? code = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "statusCode")?.Value?.Trim();
                    string? statusStr = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "statusString")?.Value?.Trim();
                    if (!string.IsNullOrEmpty(code) && code != "1")
                    {
                        return new CameraWriteResult
                        {
                            Success = false,
                            IsSupported = true,
                            ErrorMessage = $"Camera rejected record: statusCode={code} ({statusStr})."
                        };
                    }
                }

                return new CameraWriteResult { Success = true, IsSupported = true };
            }
            catch (TaskCanceledException)
            {
                return new CameraWriteResult
                {
                    Success = false,
                    IsSupported = true,
                    IsUncertainConnectionDrop = true,
                    ErrorMessage = "Write request timed out; camera state is unconfirmed."
                };
            }
            catch (HttpRequestException ex)
            {
                return new CameraWriteResult
                {
                    Success = false,
                    IsSupported = true,
                    IsUncertainConnectionDrop = true,
                    ErrorMessage = SensitiveDataRedactor.Redact(ex.Message, password)
                };
            }
            catch (Exception ex)
            {
                return new CameraWriteResult
                {
                    Success = false,
                    IsSupported = true,
                    ErrorMessage = SensitiveDataRedactor.Redact(ex.Message, password)
                };
            }
        }

        private static async Task<string?> TryGetOptionalStringAsync(HttpClient client, string path, CancellationToken ct)
        {
            try
            {
                using var resp = await client.GetAsync(path, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode) return null;
                return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                return null;
            }
        }

        private static string BuildSearchXml(string payloadStyle, string searchId, int position, int maxResults, string listType)
        {
            string escapedSearchId = SecurityElement.Escape(searchId) ?? searchId;
            string escapedType = SecurityElement.Escape(listType) ?? listType;
            if (payloadStyle == "LPLIST_XML")
            {
                return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<LPListSearchCond version=""2.0"" xmlns=""http://www.isapi.org/ver20/XMLSchema"">
  <searchID>{escapedSearchId}</searchID>
  <searchResultPosition>{position}</searchResultPosition>
  <maxResults>{maxResults}</maxResults>
  <listType>{escapedType}</listType>
</LPListSearchCond>";
            }

            return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<LicensePlateAuditSearchCond version=""2.0"" xmlns=""http://www.isapi.org/ver20/XMLSchema"">
  <searchID>{escapedSearchId}</searchID>
  <searchResultPosition>{position}</searchResultPosition>
  <maxResults>{maxResults}</maxResults>
  <listType>{escapedType}</listType>
</LicensePlateAuditSearchCond>";
        }

        private static string BuildSingleRecordAddXml(string payloadStyle, string recordId, string rawPlate, string normalizedPlate, string listType)
        {
            string plateToSend = SecurityElement.Escape(normalizedPlate) ?? normalizedPlate;
            string rawComment = SecurityElement.Escape(rawPlate) ?? rawPlate;
            string type = SecurityElement.Escape(listType) ?? listType;

            if (payloadStyle == "LPLIST_XML")
            {
                return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<LPListInfo version=""2.0"" xmlns=""http://www.isapi.org/ver20/XMLSchema"">
  <id>{recordId}</id>
  <licensePlate>{plateToSend}</licensePlate>
  <type>{type}</type>
  <cardNo>{rawComment}</cardNo>
</LPListInfo>";
            }

            return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<LicensePlateInfoList version=""2.0"" xmlns=""http://www.isapi.org/ver20/XMLSchema"">
  <LicensePlateInfo>
    <id>{recordId}</id>
    <licensePlate>{plateToSend}</licensePlate>
    <listType>{type}</listType>
    <remark>{rawComment}</remark>
  </LicensePlateInfo>
</LicensePlateInfoList>";
        }

        private sealed class ParsedPage
        {
            public List<CameraPlateEntry> Entries { get; init; } = new List<CameraPlateEntry>();
            public int TotalMatches { get; init; }
            public bool HasMore { get; init; }
        }

        private static ParsedPage ParsePlateListPage(string body, string fallbackListType)
        {
            string trimmed = body.Trim();
            if (trimmed.StartsWith("{", StringComparison.Ordinal))
            {
                return ParsePlateListPageJson(trimmed, fallbackListType);
            }

            var root = XElement.Parse(trimmed);
            string? El(XElement el, string name) =>
                el.Descendants().FirstOrDefault(x => string.Equals(x.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();

            string statusStrg = El(root, "responseStatusStrg") ?? "OK";
            int.TryParse(El(root, "totalMatches"), out int totalMatches);

            var entries = new List<CameraPlateEntry>();
            var itemNodes = root.Descendants()
                .Where(e => string.Equals(e.Name.LocalName, "LicensePlateInfo", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(e.Name.LocalName, "LPListInfo", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(e.Name.LocalName, "plateInfo", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var item in itemNodes)
            {
                string? raw = El(item, "licensePlate") ?? El(item, "plateNumber");
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (!PlateNormalizer.TryNormalize(raw, out string norm, out _)) continue;
                string listType = El(item, "listType") ?? El(item, "type") ?? fallbackListType;
                string? recId = El(item, "id");
                entries.Add(new CameraPlateEntry
                {
                    RawPlate = raw,
                    NormalizedPlate = norm,
                    ListType = listType,
                    RecordId = recId
                });
            }

            bool hasMore = string.Equals(statusStrg, "MORE", StringComparison.OrdinalIgnoreCase)
                           || (totalMatches > 0 && entries.Count > 0 && entries.Count < totalMatches);
            if (totalMatches == 0) totalMatches = entries.Count;

            return new ParsedPage
            {
                Entries = entries,
                TotalMatches = totalMatches,
                HasMore = hasMore
            };
        }

        private static ParsedPage ParsePlateListPageJson(string json, string fallbackListType)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("LicensePlateInfoList", out var inner)) root = inner;

            string statusStrg = root.TryGetProperty("responseStatusStrg", out var st) ? st.GetString() ?? "OK" : "OK";
            int totalMatches = root.TryGetProperty("totalMatches", out var tm) && tm.TryGetInt32(out int tmi) ? tmi : 0;

            var entries = new List<CameraPlateEntry>();
            JsonElement arr = default;
            if (root.TryGetProperty("LicensePlateInfo", out var lpi) && lpi.ValueKind == JsonValueKind.Array) arr = lpi;
            else if (root.TryGetProperty("MatchList", out var ml) && ml.ValueKind == JsonValueKind.Array) arr = ml;
            else if (root.TryGetProperty("LPListInfo", out var lpl) && lpl.ValueKind == JsonValueKind.Array) arr = lpl;

            if (arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    string? raw = item.TryGetProperty("licensePlate", out var p1) ? p1.GetString()
                                : item.TryGetProperty("plateNumber", out var p2) ? p2.GetString() : null;
                    if (string.IsNullOrWhiteSpace(raw) || !PlateNormalizer.TryNormalize(raw, out string norm, out _)) continue;
                    string lt = item.TryGetProperty("listType", out var lEl) ? lEl.GetString() ?? fallbackListType
                              : item.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? fallbackListType : fallbackListType;
                    string? recId = item.TryGetProperty("id", out var idEl) ? idEl.ToString() : null;
                    entries.Add(new CameraPlateEntry { RawPlate = raw, NormalizedPlate = norm, ListType = lt, RecordId = recId });
                }
            }

            bool hasMore = string.Equals(statusStrg, "MORE", StringComparison.OrdinalIgnoreCase)
                           || (totalMatches > 0 && entries.Count > 0 && entries.Count < totalMatches);
            if (totalMatches == 0) totalMatches = entries.Count;
            return new ParsedPage { Entries = entries, TotalMatches = totalMatches, HasMore = hasMore };
        }

        private static bool IsCertificateFailure(Exception ex)
        {
            for (Exception? cur = ex; cur != null; cur = cur.InnerException)
            {
                if (cur is AuthenticationException) return true;
                if (cur.Message.Contains("SSL", StringComparison.OrdinalIgnoreCase)
                    || cur.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
