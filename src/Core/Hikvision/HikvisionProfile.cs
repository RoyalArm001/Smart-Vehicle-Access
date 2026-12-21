using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace SmartVehicleAccess.Core.Hikvision
{
    public enum AnprDeliveryMode
    {
        Unsupported = 0,
        AlertStreamPullOverHttps = 1,
        HttpListeningHostOnly = 2
    }

    public sealed class UnsupportedOperationDiagnostic
    {
        public string Operation { get; init; } = string.Empty;
        public string Reason { get; init; } = string.Empty;
        public string RequiredDataToAddSupport { get; init; } = string.Empty;
    }

    public sealed class CameraCapabilitiesSnapshot
    {
        public string? Model { get; init; }
        public string? FirmwareVersion { get; init; }
        public string? SerialNumber { get; init; }
        public string? DeviceName { get; init; }
        public bool HasTrafficCapabilities { get; init; }
        public bool HasItcCapabilities { get; init; }
        public bool SupportsLicensePlateAudit { get; init; }
        public bool SupportsLPListSearch { get; init; }
        public bool SupportsSingleRecordWrite { get; init; }
        public bool SupportsAlertStream { get; init; }
        public bool SupportsHttpHosts { get; init; }
        public string RawCapabilitySummary { get; init; } = string.Empty;

        public static CameraCapabilitiesSnapshot FromResponses(
            XElement deviceInfo,
            string? systemCapsXml,
            string? trafficCapsXml,
            string? itcCapsXml,
            string? eventCapsXml)
        {
            string? El(XElement root, string name) =>
                root.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();

            string combined = string.Join("\n", new[] { systemCapsXml, trafficCapsXml, itcCapsXml, eventCapsXml }.Where(s => !string.IsNullOrWhiteSpace(s)));

            bool ContainsFlag(string? xml, params string[] tokens)
            {
                if (string.IsNullOrWhiteSpace(xml)) return false;
                foreach (var token in tokens)
                {
                    if (xml.Contains(token, StringComparison.OrdinalIgnoreCase))
                    {
                        // Check if explicitly false like <isSupportAlertStream>false</isSupportAlertStream>
                        try
                        {
                            var doc = XElement.Parse(xml);
                            var node = doc.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, token, StringComparison.OrdinalIgnoreCase));
                            if (node != null && string.Equals(node.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase))
                            {
                                return false;
                            }
                        }
                        catch
                        {
                            // non-XML or partial XML fallback
                        }
                        return true;
                    }
                }
                return false;
            }

            bool hasTraffic = !string.IsNullOrWhiteSpace(trafficCapsXml);
            bool hasItc = !string.IsNullOrWhiteSpace(itcCapsXml);

            bool lprAudit = ContainsFlag(trafficCapsXml, "isSupportLicensePlateAudit", "licensePlateAuditData");
            bool lpList = ContainsFlag(combined, "isSupportLPList", "searchLPList", "isSupportWhiteAndBlackList", "LPList");
            bool singleRecord = lprAudit || lpList || ContainsFlag(combined, "isSupportPlateListRecord", "licensePlateAuditData");
            bool alertStream = ContainsFlag(combined, "isSupportAlertStream", "alertStream", "isSupportSubscribeEvent", "EventNotificationCapabilities");
            bool httpHosts = ContainsFlag(combined, "isSupportHttpHosts", "httpHostNotification", "HttpHostNotificationList");

            var summaryParts = new List<string>();
            if (hasTraffic) summaryParts.Add("TrafficCaps=OK");
            if (hasItc) summaryParts.Add("ITCCaps=OK");
            if (lprAudit) summaryParts.Add("LicensePlateAudit=true");
            if (lpList) summaryParts.Add("LPList=true");
            if (alertStream) summaryParts.Add("AlertStream=true");
            if (httpHosts) summaryParts.Add("HttpHosts=true");

            return new CameraCapabilitiesSnapshot
            {
                Model = El(deviceInfo, "model"),
                FirmwareVersion = El(deviceInfo, "firmwareVersion"),
                SerialNumber = El(deviceInfo, "serialNumber"),
                DeviceName = El(deviceInfo, "deviceName"),
                HasTrafficCapabilities = hasTraffic,
                HasItcCapabilities = hasItc,
                SupportsLicensePlateAudit = lprAudit,
                SupportsLPListSearch = lpList,
                SupportsSingleRecordWrite = singleRecord,
                SupportsAlertStream = alertStream,
                SupportsHttpHosts = httpHosts,
                RawCapabilitySummary = summaryParts.Count > 0 ? string.Join(", ", summaryParts) : "No optional capabilities advertised"
            };
        }
    }

    public sealed class HikvisionDeviceProfile
    {
        public string ProfileId { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string DocumentedSpecification { get; init; } = string.Empty;
        public bool SupportsAllowlistRead { get; init; }
        public bool SupportsBlocklistRead { get; init; }
        public bool SupportsSingleRecordWrite { get; init; }
        public string? ListSearchEndpoint { get; init; }
        public string? SingleRecordAddEndpoint { get; init; }
        public string? SingleRecordHttpMethod { get; init; }
        public string PayloadStyle { get; init; } = "NONE"; // AUDIT_XML | LPLIST_XML
        public AnprDeliveryMode AnprDelivery { get; init; } = AnprDeliveryMode.Unsupported;
        public string? AlertStreamEndpoint { get; init; }
        public UnsupportedOperationDiagnostic? ListUnsupportedReason { get; init; }
        public UnsupportedOperationDiagnostic? AnprUnsupportedReason { get; init; }
    }

    public static class HikvisionProfileRegistry
    {
        public static HikvisionDeviceProfile Resolve(CameraCapabilitiesSnapshot caps)
        {
            string model = (caps.Model ?? string.Empty).Trim();
            string fw = (caps.FirmwareVersion ?? string.Empty).Trim();

            // 1. Capability-driven selection first (preferred over assuming endpoints from model alone)
            if (caps.SupportsLicensePlateAudit)
            {
                return BuildDeepinViewAuditProfile(caps);
            }

            if (caps.SupportsLPListSearch)
            {
                return BuildItcLPListProfile(caps);
            }

            // 2. Documented model families only when capabilities endpoint did not deny support
            // DeepinView Smart IPC LPR family (requires Traffic capabilities or documented model match)
            if (model.StartsWith("iDS-2CD7", StringComparison.OrdinalIgnoreCase)
                || model.StartsWith("DS-2CD7", StringComparison.OrdinalIgnoreCase)
                || model.StartsWith("DS-2CD4A", StringComparison.OrdinalIgnoreCase))
            {
                if (caps.HasTrafficCapabilities)
                {
                    return BuildDeepinViewAuditProfile(caps);
                }
            }

            // ITC Checkpoint camera family (DS-TCG / iDS-TCM)
            if (model.StartsWith("DS-TCG", StringComparison.OrdinalIgnoreCase)
                || model.StartsWith("iDS-TCM", StringComparison.OrdinalIgnoreCase))
            {
                if (caps.HasTrafficCapabilities || caps.HasItcCapabilities)
                {
                    return BuildItcLPListProfile(caps);
                }
            }

            // 3. Unknown or unconfirmed model/firmware: allow DeviceInfo & ANPR only if advertised,
            // and refuse guessing plate list endpoints (never overwrite full list).
            var anprMode = caps.SupportsAlertStream
                ? AnprDeliveryMode.AlertStreamPullOverHttps
                : caps.SupportsHttpHosts
                    ? AnprDeliveryMode.HttpListeningHostOnly
                    : AnprDeliveryMode.Unsupported;

            return new HikvisionDeviceProfile
            {
                ProfileId = "isapi-deviceinfo-only",
                DisplayName = "ISAPI 2.0 Core (Unverified LPR Profile)",
                DocumentedSpecification = "Hikvision ISAPI 2.0 Core System Specification (/ISAPI/System/deviceInfo only)",
                SupportsAllowlistRead = false,
                SupportsBlocklistRead = false,
                SupportsSingleRecordWrite = false,
                AnprDelivery = anprMode,
                AlertStreamEndpoint = anprMode == AnprDeliveryMode.AlertStreamPullOverHttps ? "/ISAPI/Event/notification/alertStream" : null,
                ListUnsupportedReason = new UnsupportedOperationDiagnostic
                {
                    Operation = "Allowlist/Blocklist Sync",
                    Reason = $"Camera model '{(string.IsNullOrEmpty(model) ? "unknown" : model)}' (firmware '{(string.IsNullOrEmpty(fw) ? "unknown" : fw)}') did not advertise single-record LPR list capabilities ({caps.RawCapabilitySummary}). Full-list overwrite endpoints are disabled by safety policy.",
                    RequiredDataToAddSupport = $"Provide for model '{model}' / firmware '{fw}': (1) XML output of GET /ISAPI/System/capabilities and GET /ISAPI/Traffic/capabilities, (2) official Hikvision ISAPI document name & version specifying paginated plate search and single-record allowlist/blocklist endpoints."
                },
                AnprUnsupportedReason = anprMode == AnprDeliveryMode.Unsupported
                    ? new UnsupportedOperationDiagnostic
                    {
                        Operation = "ANPR Event Stream",
                        Reason = $"Camera '{model}' ({fw}) did not advertise /ISAPI/Event/notification/alertStream or HTTP listening hosts.",
                        RequiredDataToAddSupport = "Provide GET /ISAPI/Event/capabilities XML and the Hikvision ISAPI ANPR event delivery specification for this firmware."
                    }
                    : anprMode == AnprDeliveryMode.HttpListeningHostOnly
                        ? new UnsupportedOperationDiagnostic
                        {
                            Operation = "ANPR Event Push Receiver Required",
                            Reason = "Camera supports camera-initiated HTTP push (httpHosts) only, not pull alertStream. Desktop app will not automatically open a listening port or alter Windows Firewall.",
                            RequiredDataToAddSupport = "Deploy an authenticated HTTPS reverse proxy / local receiver on your LAN and configure the camera's /ISAPI/Event/notification/httpHosts target with TLS client/token auth."
                        }
                        : null
            };
        }

        private static HikvisionDeviceProfile BuildDeepinViewAuditProfile(CameraCapabilitiesSnapshot caps)
        {
            var anprMode = caps.SupportsAlertStream || !caps.SupportsHttpHosts
                ? AnprDeliveryMode.AlertStreamPullOverHttps
                : AnprDeliveryMode.HttpListeningHostOnly;

            return new HikvisionDeviceProfile
            {
                ProfileId = "deepinview-lpr-audit-v2",
                DisplayName = "Hikvision DeepinView LPR Audit Profile",
                DocumentedSpecification = "Hikvision ISAPI Traffic & Vehicle Detection Protocol v2.6 (licensePlateAuditData paginated search & single-record PUT/POST)",
                SupportsAllowlistRead = true,
                SupportsBlocklistRead = true,
                SupportsSingleRecordWrite = true,
                ListSearchEndpoint = "/ISAPI/Traffic/channels/1/licensePlateAuditData/search",
                SingleRecordAddEndpoint = "/ISAPI/Traffic/channels/1/licensePlateAuditData/record",
                SingleRecordHttpMethod = "PUT",
                PayloadStyle = "AUDIT_XML",
                AnprDelivery = anprMode,
                AlertStreamEndpoint = anprMode == AnprDeliveryMode.AlertStreamPullOverHttps ? "/ISAPI/Event/notification/alertStream" : null
            };
        }

        private static HikvisionDeviceProfile BuildItcLPListProfile(CameraCapabilitiesSnapshot caps)
        {
            var anprMode = caps.SupportsAlertStream || !caps.SupportsHttpHosts
                ? AnprDeliveryMode.AlertStreamPullOverHttps
                : AnprDeliveryMode.HttpListeningHostOnly;

            return new HikvisionDeviceProfile
            {
                ProfileId = "itc-checkpoint-lplist-v2",
                DisplayName = "Hikvision ITC Checkpoint LPList Profile",
                DocumentedSpecification = "Hikvision ISAPI ITC Entrance/Exit Checkpoint Protocol v2.x (searchLPList paginated search & LPList/record single-record POST)",
                SupportsAllowlistRead = true,
                SupportsBlocklistRead = true,
                SupportsSingleRecordWrite = true,
                ListSearchEndpoint = "/ISAPI/Traffic/channels/1/searchLPList",
                SingleRecordAddEndpoint = "/ISAPI/Traffic/channels/1/LPList/record",
                SingleRecordHttpMethod = "POST",
                PayloadStyle = "LPLIST_XML",
                AnprDelivery = anprMode,
                AlertStreamEndpoint = anprMode == AnprDeliveryMode.AlertStreamPullOverHttps ? "/ISAPI/Event/notification/alertStream" : null
            };
        }
    }
}
