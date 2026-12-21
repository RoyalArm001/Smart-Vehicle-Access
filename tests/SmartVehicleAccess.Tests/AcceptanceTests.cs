using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using SmartVehicleAccess.Core.Hikvision;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Security;
using SmartVehicleAccess.Core.Services;
using SmartVehicleAccess.Core.Storage;
using Xunit;

namespace SmartVehicleAccess.Tests
{
    internal sealed class MockHikvisionHttpClientFactory : IHikvisionHttpClientFactory
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public MockHikvisionHttpClientFactory(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        public HttpClient CreateClient(
            Uri baseUri,
            string username,
            string password,
            string? pinnedCertThumbprint,
            TimeSpan timeout,
            Action<string>? onCertificateSeen = null)
        {
            onCertificateSeen?.Invoke("AABBCCDD11223344");
            var handler = new DelegateHandler(_responder);
            return new HttpClient(handler, disposeHandler: true)
            {
                BaseAddress = baseUri,
                Timeout = timeout
            };
        }

        private sealed class DelegateHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _fn;
            public DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) => _fn = fn;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => _fn(request, cancellationToken);
        }
    }

    internal sealed class StubAuthenticodeVerifier : IAuthenticodeVerifier
    {
        private readonly bool _valid;
        private readonly string? _subject;
        private readonly string _reason;

        public StubAuthenticodeVerifier(bool valid, string? subject, string reason)
        {
            _valid = valid;
            _subject = subject;
            _reason = reason;
        }

        public bool VerifyExecutable(string exePath, out string? signerSubject, out string reason)
        {
            signerSubject = _subject;
            reason = _reason;
            return _valid;
        }
    }

    internal sealed class TempTestDir : IDisposable
    {
        public string Path { get; }
        public TempTestDir()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sva-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }
        public void Dispose()
        {
            try { if (Directory.Exists(Path)) Directory.Delete(Path, true); } catch { }
        }
    }

    public sealed class AcceptanceTests
    {
        private static CameraConfig MakeCamera(string id = "cam-1", CameraDirectionMode dir = CameraDirectionMode.Bidirectional)
        {
            return new CameraConfig
            {
                Id = id,
                Name = "North Gate ANPR",
                Host = "192.168.10.50",
                HttpsPort = 443,
                Username = "admin",
                CheckpointName = "Gate 1",
                DirectionMode = dir
            };
        }

        private static HttpResponseMessage XmlResp(string xml, HttpStatusCode code = HttpStatusCode.OK)
        {
            return new HttpResponseMessage(code)
            {
                Content = new StringContent(xml, Encoding.UTF8, "application/xml")
            };
        }

        private const string DeepinViewInfoXml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<DeviceInfo version=""2.0"" xmlns=""http://www.isapi.org/ver20/XMLSchema"">
  <deviceName>Gate1-ANPR</deviceName>
  <model>iDS-2CD7A26G0/P-IZHS</model>
  <serialNumber>DS-2CD7A-001</serialNumber>
  <firmwareVersion>V5.7.15 build 230801</firmwareVersion>
</DeviceInfo>";

        private const string TrafficCapsAuditXml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<TrafficCapabilities>
  <isSupportLicensePlateAudit>true</isSupportLicensePlateAudit>
  <isSupportPlateListRecord>true</isSupportPlateListRecord>
</TrafficCapabilities>";

        private const string EventCapsAlertXml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<EventCapabilities>
  <isSupportAlertStream>true</isSupportAlertStream>
</EventCapabilities>";

        private static string BuildAuditSearchResp(IEnumerable<string> plates, string statusStrg = "OK", int totalMatches = -1)
        {
            var list = plates.ToList();
            int total = totalMatches >= 0 ? totalMatches : list.Count;
            var items = string.Join("\n", list.Select((p, idx) =>
                $"<LicensePlateInfo><id>{idx + 1}</id><licensePlate>{p}</licensePlate><listType>whiteList</listType></LicensePlateInfo>"));
            return $@"<?xml version=""1.0"" encoding=""utf-8""?>
<LicensePlateAuditSearchResult>
  <responseStatusStrg>{statusStrg}</responseStatusStrg>
  <totalMatches>{total}</totalMatches>
  <numOfMatches>{list.Count}</numOfMatches>
  <LicensePlateInfoList>{items}</LicensePlateInfoList>
</LicensePlateAuditSearchResult>";
        }

        [Fact]
        public async Task PlateAlreadyInCamera_ShowsGreenConfirmed_ZeroWriteCommands()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var creds = new DpapiCredentialStore(tmp.Path);
            var cam = MakeCamera();
            repo.UpsertCamera(cam);
            creds.SetCameraPassword(cam.Id, "CamPass!23");

            int writeCalls = 0;
            var factory = new MockHikvisionHttpClientFactory(async (req, ct) =>
            {
                string path = req.RequestUri!.AbsolutePath;
                if (path == "/ISAPI/System/deviceInfo") return XmlResp(DeepinViewInfoXml);
                if (path == "/ISAPI/Traffic/capabilities") return XmlResp(TrafficCapsAuditXml);
                if (path == "/ISAPI/Event/capabilities") return XmlResp(EventCapsAlertXml);
                if (path.EndsWith("/licensePlateAuditData/search"))
                {
                    string body = await req.Content!.ReadAsStringAsync(ct);
                    if (body.Contains("blackList")) return XmlResp(BuildAuditSearchResp(Array.Empty<string>()));
                    return XmlResp(BuildAuditSearchResp(new[] { "AB123", "99ZZ999" }));
                }
                if (path.EndsWith("/licensePlateAuditData/record"))
                {
                    Interlocked.Increment(ref writeCalls);
                    return XmlResp("<ResponseStatus><statusCode>1</statusCode></ResponseStatus>");
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var sync = new PlateSyncService(repo, creds, new HikvisionIsapiService(factory));
            var outcome = await sync.AddAndSyncPlateAsync(cam.Id, "ab-123");

            Assert.True(outcome.Success);
            Assert.Equal(PlateSyncStatus.AlreadyOnDevice, outcome.Status);
            Assert.Equal(0, outcome.WriteCommandsSent);
            Assert.Equal(0, writeCalls);
            Assert.NotNull(outcome.Record?.LastConfirmedAtUtc);
            Assert.Equal("ab-123", outcome.Record?.RawPlate);
            Assert.Equal("AB123", outcome.Record?.NormalizedPlate);
        }

        [Fact]
        public async Task MissingPlate_SendsOneSingleRecordAdd_AndConfirmsOnReadbackWithPagination()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var creds = new DpapiCredentialStore(tmp.Path);
            var cam = MakeCamera();
            repo.UpsertCamera(cam);
            creds.SetCameraPassword(cam.Id, "CamPass!23");

            var allowList = new List<string> { "11AA111", "22BB222" };
            int writeCalls = 0;
            string? capturedWritePayload = null;

            var factory = new MockHikvisionHttpClientFactory(async (req, ct) =>
            {
                string path = req.RequestUri!.AbsolutePath;
                if (path == "/ISAPI/System/deviceInfo") return XmlResp(DeepinViewInfoXml);
                if (path == "/ISAPI/Traffic/capabilities") return XmlResp(TrafficCapsAuditXml);
                if (path == "/ISAPI/Event/capabilities") return XmlResp(EventCapsAlertXml);
                if (path.EndsWith("/licensePlateAuditData/search"))
                {
                    string body = await req.Content!.ReadAsStringAsync(ct);
                    if (body.Contains("blackList")) return XmlResp(BuildAuditSearchResp(Array.Empty<string>()));

                    var doc = XElement.Parse(body);
                    int pos = int.Parse(doc.Descendants().First(e => e.Name.LocalName == "searchResultPosition").Value);
                    if (pos == 0)
                    {
                        return XmlResp(BuildAuditSearchResp(allowList.Take(1), "MORE", allowList.Count));
                    }
                    return XmlResp(BuildAuditSearchResp(allowList.Skip(pos), "OK", allowList.Count));
                }
                if (path.EndsWith("/licensePlateAuditData/record"))
                {
                    Interlocked.Increment(ref writeCalls);
                    capturedWritePayload = await req.Content!.ReadAsStringAsync(ct);
                    var doc = XElement.Parse(capturedWritePayload);
                    string plate = doc.Descendants().First(e => e.Name.LocalName == "licensePlate").Value;
                    allowList.Add(plate);
                    return XmlResp("<ResponseStatus><statusCode>1</statusCode></ResponseStatus>");
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var sync = new PlateSyncService(repo, creds, new HikvisionIsapiService(factory));
            var outcome = await sync.AddAndSyncPlateAsync(cam.Id, "35 AA-777");

            Assert.True(outcome.Success);
            Assert.Equal(PlateSyncStatus.AddedAndVerified, outcome.Status);
            Assert.Equal(1, outcome.WriteCommandsSent);
            Assert.Equal(1, writeCalls);
            Assert.True(outcome.ReadCommandsSent >= 3); // blocklist + allowlist + readback
            Assert.NotNull(outcome.Record?.LastConfirmedAtUtc);
            Assert.Contains("35AA777", capturedWritePayload);
            Assert.DoesNotContain("11AA111", capturedWritePayload); // proved single-record, NOT full-list overwrite
        }

        [Fact]
        public async Task TimeoutDuringWrite_MarksUnconfirmed_AndNextAttemptReadsFirstWithoutDuplicateWrite()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var creds = new DpapiCredentialStore(tmp.Path);
            var cam = MakeCamera();
            repo.UpsertCamera(cam);
            creds.SetCameraPassword(cam.Id, "CamPass!23");

            var allowList = new List<string>();
            int writeCalls = 0;

            var factory = new MockHikvisionHttpClientFactory(async (req, ct) =>
            {
                string path = req.RequestUri!.AbsolutePath;
                if (path == "/ISAPI/System/deviceInfo") return XmlResp(DeepinViewInfoXml);
                if (path == "/ISAPI/Traffic/capabilities") return XmlResp(TrafficCapsAuditXml);
                if (path.EndsWith("/licensePlateAuditData/search"))
                {
                    string body = await req.Content!.ReadAsStringAsync(ct);
                    if (body.Contains("blackList")) return XmlResp(BuildAuditSearchResp(Array.Empty<string>()));
                    return XmlResp(BuildAuditSearchResp(allowList));
                }
                if (path.EndsWith("/licensePlateAuditData/record"))
                {
                    Interlocked.Increment(ref writeCalls);
                    string body = await req.Content!.ReadAsStringAsync(ct);
                    var doc = XElement.Parse(body);
                    allowList.Add(doc.Descendants().First(e => e.Name.LocalName == "licensePlate").Value);
                    // Simulate connection timeout AFTER camera actually accepted write
                    throw new TaskCanceledException("Simulated network drop before response");
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var sync1 = new PlateSyncService(repo, creds, new HikvisionIsapiService(factory));
            var first = await sync1.AddAndSyncPlateAsync(cam.Id, "77 CC 777");

            Assert.False(first.Success);
            Assert.Equal(PlateSyncStatus.UnconfirmedAfterWrite, first.Status);
            Assert.Null(first.Record?.LastConfirmedAtUtc);
            Assert.Equal(1, writeCalls);

            // Simulate app restart with new service instance reading persisted DB state
            var sync2 = new PlateSyncService(repo, creds, new HikvisionIsapiService(factory));
            var retry = await sync2.AddAndSyncPlateAsync(cam.Id, "77 CC 777");

            Assert.True(retry.Success);
            Assert.Equal(PlateSyncStatus.AddedAndVerified, retry.Status);
            Assert.Equal(0, retry.WriteCommandsSent);
            Assert.Equal(1, writeCalls); // never sent a second write!
            Assert.NotNull(retry.Record?.LastConfirmedAtUtc);
        }

        [Fact]
        public async Task PlateInForbiddenBlocklist_ReportsConflict_ZeroWriteCommands()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var creds = new DpapiCredentialStore(tmp.Path);
            var cam = MakeCamera();
            repo.UpsertCamera(cam);
            creds.SetCameraPassword(cam.Id, "CamPass!23");

            int writeCalls = 0;
            var factory = new MockHikvisionHttpClientFactory(async (req, ct) =>
            {
                string path = req.RequestUri!.AbsolutePath;
                if (path == "/ISAPI/System/deviceInfo") return XmlResp(DeepinViewInfoXml);
                if (path == "/ISAPI/Traffic/capabilities") return XmlResp(TrafficCapsAuditXml);
                if (path.EndsWith("/licensePlateAuditData/search"))
                {
                    string body = await req.Content!.ReadAsStringAsync(ct);
                    if (body.Contains("blackList")) return XmlResp(BuildAuditSearchResp(new[] { "99XX999" }));
                    return XmlResp(BuildAuditSearchResp(Array.Empty<string>()));
                }
                if (path.EndsWith("/licensePlateAuditData/record"))
                {
                    Interlocked.Increment(ref writeCalls);
                    return XmlResp("<ResponseStatus><statusCode>1</statusCode></ResponseStatus>");
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var sync = new PlateSyncService(repo, creds, new HikvisionIsapiService(factory));
            var outcome = await sync.AddAndSyncPlateAsync(cam.Id, "99-XX-999");

            Assert.False(outcome.Success);
            Assert.Equal(PlateSyncStatus.BlockedConflict, outcome.Status);
            Assert.Equal(0, outcome.WriteCommandsSent);
            Assert.Equal(0, writeCalls);
        }

        [Fact]
        public async Task RapidDoubleClick_PreventsDuplicateWriteCommands()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var creds = new DpapiCredentialStore(tmp.Path);
            var cam = MakeCamera();
            repo.UpsertCamera(cam);
            creds.SetCameraPassword(cam.Id, "CamPass!23");

            var allowList = new ConcurrentBag<string>();
            int writeCalls = 0;
            var factory = new MockHikvisionHttpClientFactory(async (req, ct) =>
            {
                string path = req.RequestUri!.AbsolutePath;
                if (path == "/ISAPI/System/deviceInfo") return XmlResp(DeepinViewInfoXml);
                if (path == "/ISAPI/Traffic/capabilities") return XmlResp(TrafficCapsAuditXml);
                if (path.EndsWith("/licensePlateAuditData/search"))
                {
                    string body = await req.Content!.ReadAsStringAsync(ct);
                    if (body.Contains("blackList")) return XmlResp(BuildAuditSearchResp(Array.Empty<string>()));
                    return XmlResp(BuildAuditSearchResp(allowList));
                }
                if (path.EndsWith("/licensePlateAuditData/record"))
                {
                    await Task.Delay(80, ct);
                    Interlocked.Increment(ref writeCalls);
                    string body = await req.Content!.ReadAsStringAsync(ct);
                    var doc = XElement.Parse(body);
                    allowList.Add(doc.Descendants().First(e => e.Name.LocalName == "licensePlate").Value);
                    return XmlResp("<ResponseStatus><statusCode>1</statusCode></ResponseStatus>");
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            var sync = new PlateSyncService(repo, creds, new HikvisionIsapiService(factory));
            var t1 = sync.AddAndSyncPlateAsync(cam.Id, "55EE555");
            var t2 = sync.AddAndSyncPlateAsync(cam.Id, "55 EE 555");
            var results = await Task.WhenAll(t1, t2);

            Assert.Equal(1, writeCalls);
            Assert.All(results, r => Assert.True(r.Success));
        }

        [Fact]
        public void DuplicateAnprEventDelivery_CreatesSinglePassageAndSingleOccupancyDelta()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var cam = MakeCamera("cam-entry", CameraDirectionMode.EntryOnly);
            repo.UpsertCamera(cam);
            var flow = new ParkingFlowService(repo);

            string alertXml = @"<EventNotificationAlert>
  <UUID>evt-9901</UUID>
  <eventType>ANPR</eventType>
  <dateTime>2026-12-21T08:30:00Z</dateTime>
  <ANPR><licensePlate>35 AA 777</licensePlate><direction>forward</direction><confidenceLevel>96</confidenceLevel></ANPR>
</EventNotificationAlert>";
            Assert.True(AnprAlertParser.TryParseXmlAlert(alertXml, out var parsed));
            Assert.NotNull(parsed);

            var first = flow.IngestAnprAlert(cam, parsed!);
            var second = flow.IngestAnprAlert(cam, parsed!);

            Assert.True(first.Accepted);
            Assert.False(first.WasDuplicate);
            Assert.Equal(1, first.CurrentOccupancy);

            Assert.False(second.Accepted);
            Assert.True(second.WasDuplicate);
            Assert.Equal(1, second.CurrentOccupancy);
            Assert.Single(repo.GetPassages());
        }

        [Fact]
        public void UncertainDirection_RecordedInHistory_ZeroOccupancyChange()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var cam = MakeCamera("cam-bi", CameraDirectionMode.Bidirectional);
            repo.UpsertCamera(cam);
            var flow = new ParkingFlowService(repo);

            var enterAlert = new ParsedAnprAlert
            {
                DeviceEventId = "evt-in-1",
                RawPlate = "10 AA 100",
                NormalizedPlate = "10AA100",
                CapturedAtUtc = DateTime.UtcNow.AddMinutes(-2),
                RawDirection = "forward",
                Confidence = 0.95
            };
            var r1 = flow.IngestAnprAlert(cam, enterAlert);
            Assert.Equal(1, r1.CurrentOccupancy);

            var uncertainAlert = new ParsedAnprAlert
            {
                DeviceEventId = "evt-unk-2",
                RawPlate = "20 BB 200",
                NormalizedPlate = "20BB200",
                CapturedAtUtc = DateTime.UtcNow,
                RawDirection = "sideways-unknown",
                Confidence = 0.88
            };
            var r2 = flow.IngestAnprAlert(cam, uncertainAlert);

            Assert.True(r2.Accepted);
            Assert.Equal(TrafficDirection.Uncertain, r2.Passage?.ResolvedDirection);
            Assert.Equal(0, r2.Passage?.OccupancyDelta);
            Assert.Equal(1, r2.CurrentOccupancy);
            Assert.Equal(2, repo.GetPassages().Count);
        }

        [Fact]
        public void VersionComparison_V110IsNewerThanV19_AndIgnoresPrereleases()
        {
            Assert.True(AppVersion.TryParse("v1.10", out var v110));
            Assert.True(AppVersion.TryParse("v1.9", out var v19));
            Assert.True(v110 > v19);
            Assert.False(v19 > v110);

            string json = @"[
  { ""tag_name"": ""v1.11-beta.1"", ""draft"": false, ""prerelease"": true, ""name"": ""Beta"", ""body"": """", ""html_url"": ""https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.11-beta.1"",
    ""assets"": [ { ""name"": ""SmartVehicleAccess-Windows-x64.zip"", ""size"": 100, ""browser_download_url"": ""https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/download/v1.11-beta.1/SmartVehicleAccess-Windows-x64.zip"" } ] },
  { ""tag_name"": ""v1.9"", ""draft"": false, ""prerelease"": false, ""name"": ""1.9"", ""body"": ""Older"", ""html_url"": ""https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.9"",
    ""assets"": [ { ""name"": ""SmartVehicleAccess-Windows-x64.zip"", ""size"": 100, ""browser_download_url"": ""https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/download/v1.9/SmartVehicleAccess-Windows-x64.zip"" } ] },
  { ""tag_name"": ""v1.10"", ""draft"": false, ""prerelease"": false, ""name"": ""1.10"", ""body"": ""Newer"", ""html_url"": ""https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.10"",
    ""assets"": [ { ""name"": ""SmartVehicleAccess-Windows-x64.zip"", ""size"": 200, ""browser_download_url"": ""https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/download/v1.10/SmartVehicleAccess-Windows-x64.zip"" } ] }
]";
            var best = UpdateService.ParseBestStableRelease(json, v19);
            Assert.NotNull(best);
            Assert.Equal("v1.10", best!.TagName);
            Assert.True(best.IsNewerThanCurrent);

            Assert.True(UpdateService.IsOfficialDownloadUrl("https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/download/v1.10/SmartVehicleAccess-Windows-x64.zip"));
            Assert.False(UpdateService.IsOfficialDownloadUrl("https://evil.example.com/SmartVehicleAccess-Windows-x64.zip"));
            Assert.False(UpdateService.IsOfficialDownloadUrl("http://github.com/RoyalArm001/Smart-Vehicle-Access/releases/download/v1.10/SmartVehicleAccess-Windows-x64.zip"));
        }

        [Fact]
        public void TamperedOrUntrustedPackage_Rejected_WhileSignedManifestPasses()
        {
            using var tmp = new TempTestDir();
            string zipPath = Path.Combine(tmp.Path, UpdateService.WindowsAssetName);
            string extractDir = Path.Combine(tmp.Path, "extracted");

            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("SmartVehicleAccess.exe");
                using var sw = new StreamWriter(entry.Open());
                sw.Write("FAKE-EXE-CONTENT-V1.10");
            }

            string realHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zipPath))).ToUpperInvariant();
            string checksums = $"{realHash}  {UpdateService.WindowsAssetName}\n";

            // 1. Tampered hash -> rejected
            var unsignedSvc = new UpdateService(
                authenticodeVerifier: new StubAuthenticodeVerifier(false, null, "Unsigned"),
                trustedManifestPublicKeyPem: null);
            var tampered = unsignedSvc.VerifyPackage(zipPath, $"00000000  {UpdateService.WindowsAssetName}\n", null, extractDir);
            Assert.False(tampered.IntegrityPassed);
            Assert.False(tampered.CanAutoInstall);

            // 2. Valid hash, but no Authenticode & no signing key -> blocked from auto-install!
            var unverified = unsignedSvc.VerifyPackage(zipPath, checksums, null, extractDir);
            Assert.True(unverified.IntegrityPassed);
            Assert.False(unverified.PublisherAuthenticated);
            Assert.False(unverified.CanAutoInstall);
            Assert.True(unverified.MissingSigningKeySetup);

            // 3. Valid hash + RSA-SHA256 signed manifest -> accepted!
            using var rsa = RSA.Create(2048);
            string pubPem = rsa.ExportSubjectPublicKeyInfoPem();
            byte[] validSig = rsa.SignData(Encoding.UTF8.GetBytes(checksums), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var signedSvc = new UpdateService(
                authenticodeVerifier: new StubAuthenticodeVerifier(false, null, "Unsigned"),
                trustedManifestPublicKeyPem: pubPem);

            var ok = signedSvc.VerifyPackage(zipPath, checksums, validSig, extractDir);
            Assert.True(ok.IntegrityPassed);
            Assert.True(ok.PublisherAuthenticated);
            Assert.True(ok.CanAutoInstall);

            // 4. Modified signature -> rejected!
            byte[] badSig = (byte[])validSig.Clone();
            badSig[0] ^= 0xFF;
            var bad = signedSvc.VerifyPackage(zipPath, checksums, badSig, extractDir);
            Assert.False(bad.PublisherAuthenticated);
            Assert.False(bad.CanAutoInstall);
        }

        [Fact]
        public void UpdateFailureAndRollback_PreservesSettingsDbPlatesHistoryAndDpapiSecrets()
        {
            using var tmp = new TempTestDir();
            string dataDir = Path.Combine(tmp.Path, "appdata");
            string currentExe = Path.Combine(tmp.Path, "SmartVehicleAccess.exe");
            string newExe = Path.Combine(tmp.Path, "SmartVehicleAccess.new.exe");

            File.WriteAllText(currentExe, "ORIGINAL-V1.7-BINARY");
            File.WriteAllText(newExe, "BROKEN-V1.8-BINARY");

            using (var repo = new LocalRepository(dataDir))
            {
                repo.SaveSettings(new AppSettingsRecord { SiteName = "Yerevan Central", Language = 3, DarkTheme = true });
                var cam = MakeCamera();
                repo.UpsertCamera(cam);
                repo.UpsertPlate(new PlateRecord
                {
                    CameraId = cam.Id,
                    RawPlate = "35 AA 777",
                    NormalizedPlate = "35AA777",
                    SyncStatus = PlateSyncStatus.AddedAndVerified,
                    LastConfirmedAtUtc = DateTime.UtcNow
                });
                new ParkingFlowService(repo).IngestAnprAlert(cam, new ParsedAnprAlert
                {
                    DeviceEventId = "evt-keep-1",
                    RawPlate = "35 AA 777",
                    NormalizedPlate = "35AA777",
                    CapturedAtUtc = DateTime.UtcNow,
                    RawDirection = "forward",
                    Confidence = 0.99
                });
            }

            var creds = new DpapiCredentialStore(dataDir);
            creds.SetCameraPassword("cam-1", "TopSecretCamera!99");

            var applyResult = UpdateService.ApplyVerifiedUpdateWithRollback(
                currentExe,
                newExe,
                dataDir,
                "v1.7",
                "v1.8",
                exeUnderTest =>
                {
                    // Simulate new version corrupting DB during failed migration and exiting non-zero
                    File.WriteAllText(Path.Combine(dataDir, "access.db"), "CORRUPT");
                    return false;
                });

            Assert.False(applyResult.Success);
            Assert.True(applyResult.RolledBack);
            Assert.Equal("ORIGINAL-V1.7-BINARY", File.ReadAllText(currentExe));

            // Verify settings, camera, plates, passage history & DPAPI secret are 100% preserved!
            using (var restoredRepo = new LocalRepository(dataDir))
            {
                var settings = restoredRepo.GetSettings();
                Assert.Equal("Yerevan Central", settings.SiteName);
                Assert.Equal(3, settings.Language);
                Assert.True(settings.DarkTheme);
                Assert.Single(restoredRepo.GetCameras());
                Assert.Single(restoredRepo.GetPlates("cam-1"));
                Assert.Single(restoredRepo.GetPassages());
                Assert.Contains(restoredRepo.GetUpdateHistory(), u => u.Status == "ROLLED_BACK");
            }
            Assert.Equal("TopSecretCamera!99", creds.GetCameraPassword("cam-1"));
        }

        [Fact]
        public async Task UnsupportedFirmwareAndDpapiSecurity_NeverLeaksPassword()
        {
            using var tmp = new TempTestDir();
            var creds = new DpapiCredentialStore(tmp.Path);
            creds.SetCameraPassword("cam-x", "UltraSecretPassword#1");

            // Secret file must NOT contain plaintext password
            string rawSecretsFile = File.ReadAllText(creds.SecretsFilePath);
            Assert.DoesNotContain("UltraSecretPassword#1", rawSecretsFile);
            Assert.Equal("UltraSecretPassword#1", creds.GetCameraPassword("cam-x"));

            string redacted = SensitiveDataRedactor.Redact("Error connecting with UltraSecretPassword#1 to https://admin:UltraSecretPassword#1@10.0.0.5", "UltraSecretPassword#1");
            Assert.DoesNotContain("UltraSecretPassword#1", redacted);

            // Unknown camera without Traffic/ITC capabilities -> DeviceInfo succeeds, list sync returns clear diagnostic
            var factory = new MockHikvisionHttpClientFactory((req, ct) =>
            {
                if (req.RequestUri!.AbsolutePath == "/ISAPI/System/deviceInfo")
                {
                    return Task.FromResult(XmlResp("<DeviceInfo><model>UNKNOWN-CUSTOM-900</model><firmwareVersion>V1.0.0</firmwareVersion></DeviceInfo>"));
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            var isapi = new HikvisionIsapiService(factory);
            var cam = MakeCamera("cam-x");
            var conn = await isapi.ConnectAndInspectAsync(cam, "UltraSecretPassword#1");
            Assert.True(conn.Success);
            Assert.Equal("UNKNOWN-CUSTOM-900", conn.Model);
            Assert.False(conn.Profile?.SupportsAllowlistRead);
            Assert.NotNull(conn.Profile?.ListUnsupportedReason);
            Assert.Contains("UNKNOWN-CUSTOM-900", conn.Profile!.ListUnsupportedReason!.Reason);
            Assert.Contains("/ISAPI/Traffic/capabilities", conn.Profile.ListUnsupportedReason.RequiredDataToAddSupport);

            // Non-HTTPS URL must be rejected
            Assert.Throws<InvalidOperationException>(() =>
                new DefaultHikvisionHttpClientFactory().CreateClient(new Uri("http://192.168.1.10"), "admin", "p", null, TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void MultipartStreamAndOutageIntervals_AndLateDuplicateEventProtection()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var cam = MakeCamera("cam-bi", CameraDirectionMode.Bidirectional);
            repo.UpsertCamera(cam);
            var flow = new ParkingFlowService(repo);

            // 1. Extract EventNotificationAlert XML blocks from multipart/mixed chunked stream buffer
            var sb = new StringBuilder();
            sb.Append("--boundary\r\nContent-Type: application/xml\r\n\r\n");
            sb.Append("<EventNotificationAlert><UUID>stream-1</UUID><eventType>ANPR</eventType><dateTime>2026-12-21T08:00:00Z</dateTime><ANPR><licensePlate>44DD444</licensePlate><direction>enter</direction><confidenceLevel>92</confidenceLevel></ANPR></EventNotificationAlert>");
            sb.Append("\r\n--boundary\r\nContent-Type: application/xml\r\n\r\n");
            sb.Append("<EventNotificationAlert><UUID>stream-2</UUID><eventType>ANPR</eventType><dateTime>2026-12-21T08:00:02Z</dateTime><ANPR><licensePlate>44DD444</licensePlate><direction>enter</direction><confidenceLevel>91</confidenceLevel></ANPR></EventNotificationAlert>");

            var blocks = AnprAlertParser.ExtractXmlBlocksFromStreamBuffer(sb).ToList();
            Assert.Equal(2, blocks.Count);
            Assert.True(AnprAlertParser.TryParseXmlAlert(blocks[0], out var a1));
            Assert.True(AnprAlertParser.TryParseXmlAlert(blocks[1], out var a2));

            var res1 = flow.IngestAnprAlert(cam, a1!);
            // Second frame within default 5s dedup window even with distinct UUID must NOT double-count occupancy!
            var res2 = flow.IngestAnprAlert(cam, a2!);
            Assert.Equal(1, res1.CurrentOccupancy);
            Assert.Equal(0, res2.Passage?.OccupancyDelta);
            Assert.Equal(1, res2.CurrentOccupancy);

            // 2. Late/out-of-order historical event flagged IsLate
            var lateAlert = new ParsedAnprAlert
            {
                DeviceEventId = "stream-late",
                RawPlate = "55EE555",
                NormalizedPlate = "55EE555",
                CapturedAtUtc = new DateTime(2026, 12, 21, 7, 50, 0, DateTimeKind.Utc),
                RawDirection = "leave",
                Confidence = 0.90
            };
            var resLate = flow.IngestAnprAlert(cam, lateAlert);
            Assert.True(resLate.WasLate);
            Assert.Equal(TrafficDirection.Exit, resLate.Passage?.ResolvedDirection);

            // 3. Outage interval recorded without fabricating missed passages
            string outageId = repo.StartOutage(cam.Id, cam.Name, "Network timeout");
            Assert.Equal(1, repo.GetParkingSummary().ActiveOutages);
            repo.EndOpenOutages(cam.Id);
            var outages = repo.GetOutages(cam.Id);
            Assert.Single(outages);
            Assert.Equal(outageId, outages[0].Id);
            Assert.NotNull(outages[0].EndedAtUtc);
            Assert.Equal(0, repo.GetParkingSummary().ActiveOutages);
        }

        [Fact]
        public async Task GitHubAttestationVerifier_AcceptsValidSlsaBundle_AndRejectsTamperedOrWrongRepo()
        {
            using var rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var rootReq = new CertificateRequest("CN=TestFulcioRoot, O=Test", rootKey, HashAlgorithmName.SHA256);
            rootReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            rootReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            using var rootCert = rootReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

            using var leafKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var leafReq = new CertificateRequest("CN=GitHubActionsLeaf", leafKey, HashAlgorithmName.SHA256);
            leafReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            leafReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            var san = new SubjectAlternativeNameBuilder();
            san.AddUri(new Uri("https://github.com/RoyalArm001/Smart-Vehicle-Access/.github/workflows/release.yml@refs/heads/main"));
            leafReq.CertificateExtensions.Add(san.Build());
            leafReq.CertificateExtensions.Add(new X509Extension(new Oid("1.3.6.1.4.1.57264.1.8"), Encoding.UTF8.GetBytes("https://token.actions.githubusercontent.com"), false));
            leafReq.CertificateExtensions.Add(new X509Extension(new Oid("1.3.6.1.4.1.57264.1.12"), Encoding.UTF8.GetBytes("https://github.com/RoyalArm001/Smart-Vehicle-Access"), false));
            leafReq.CertificateExtensions.Add(new X509Extension(new Oid("1.3.6.1.4.1.57264.1.14"), Encoding.UTF8.GetBytes("refs/heads/main"), false));

            byte[] serial = RandomNumberGenerator.GetBytes(8);
            using var leafCert = leafReq.Create(rootCert, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5), serial);

            using var tmp = new TempTestDir();
            string zipPath = Path.Combine(tmp.Path, UpdateService.WindowsAssetName);
            string extractDir = Path.Combine(tmp.Path, "extracted");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("SmartVehicleAccess.exe");
                using var sw = new StreamWriter(entry.Open());
                sw.Write("VERIFIED-ATTESTED-V1.8");
            }
            string zipShaLower = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zipPath))).ToLowerInvariant();
            string checksums = $"{zipShaLower.ToUpperInvariant()}  {UpdateService.WindowsAssetName}\n";

            string MakeBundle(string repoUrl, string branchRef, string subjectSha)
            {
                var payloadObj = new
                {
                    _type = "https://in-toto.io/Statement/v1",
                    subject = new[] { new { name = UpdateService.WindowsAssetName, digest = new { sha256 = subjectSha } } },
                    predicateType = "https://slsa.dev/provenance/v1",
                    predicate = new
                    {
                        buildDefinition = new
                        {
                            externalParameters = new
                            {
                                workflow = new { repository = repoUrl, @ref = branchRef }
                            }
                        }
                    }
                };
                string payloadType = "application/vnd.in-toto+json";
                byte[] payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payloadObj));
                byte[] pae = GitHubAttestationVerifier.ComputeDssePae(payloadType, payloadBytes);
                byte[] sig = leafKey.SignData(pae, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

                var bundle = new
                {
                    mediaType = "application/vnd.dev.sigstore.bundle.v0.3+json",
                    verificationMaterial = new
                    {
                        certificate = new { rawBytes = Convert.ToBase64String(leafCert.RawData) }
                    },
                    dsseEnvelope = new
                    {
                        payloadType,
                        payload = Convert.ToBase64String(payloadBytes),
                        signatures = new[] { new { sig = Convert.ToBase64String(sig) } }
                    }
                };
                return JsonSerializer.Serialize(bundle);
            }

            var trustedRoots = new X509Certificate2Collection { rootCert };
            var verifier = new GitHubAttestationVerifier(trustedRoots);

            // 1. Valid bundle -> verified
            string validBundle = MakeBundle("https://github.com/RoyalArm001/Smart-Vehicle-Access", "refs/heads/main", zipShaLower);
            var ok = verifier.VerifyBundle(validBundle, zipShaLower, "https://github.com/RoyalArm001/Smart-Vehicle-Access", "refs/heads/main");
            Assert.True(ok.Verified);

            // 2. Wrong repo / branch -> rejected
            string forkBundle = MakeBundle("https://github.com/attacker/Smart-Vehicle-Access", "refs/heads/main", zipShaLower);
            var badRepo = verifier.VerifyBundle(forkBundle, zipShaLower, "https://github.com/RoyalArm001/Smart-Vehicle-Access", "refs/heads/main");
            Assert.False(badRepo.Verified);

            // 3. Untrusted root -> rejected
            var defaultVerifier = new GitHubAttestationVerifier();
            var badRoot = defaultVerifier.VerifyBundle(validBundle, zipShaLower, "https://github.com/RoyalArm001/Smart-Vehicle-Access", "refs/heads/main");
            Assert.False(badRoot.Verified);

            // 4. End-to-end UpdateService.VerifyPackageWithAttestationAsync fetching mocked GitHub attestation API
            string attApiResp = JsonSerializer.Serialize(new
            {
                attestations = new[] { new { bundle = JsonDocument.Parse(validBundle).RootElement } }
            });
            var mockHttp = new HttpClient(new StubResponseHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath.EndsWith($"/attestations/sha256:{zipShaLower}"))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(attApiResp, Encoding.UTF8, "application/json")
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }));

            var upd = new UpdateService(
                httpClient: mockHttp,
                authenticodeVerifier: new StubAuthenticodeVerifier(false, null, "Unsigned"),
                attestationVerifier: verifier);

            var verifiedRes = await upd.VerifyPackageWithAttestationAsync(zipPath, checksums, null, extractDir);
            Assert.True(verifiedRes.IntegrityPassed);
            Assert.True(verifiedRes.PublisherAuthenticated);
            Assert.True(verifiedRes.CanAutoInstall);
        }

        [Fact]
        public void AutoUpdateModeSetting_PersistsToSqlite()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var s = repo.GetSettings();
            Assert.Equal(AutoUpdateMode.AutoDownloadAndUpdate, s.UpdateMode);
            s.UpdateMode = AutoUpdateMode.CheckAndNotify;
            s.UpdateCheckIntervalMinutes = 15;
            repo.SaveSettings(s);

            var reloaded = repo.GetSettings();
            Assert.Equal(AutoUpdateMode.CheckAndNotify, reloaded.UpdateMode);
            Assert.Equal(15, reloaded.UpdateCheckIntervalMinutes);
        }

        private sealed class StubResponseHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
            public StubResponseHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) => _fn = fn;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(_fn(request));
        }

        [Fact]
        public void ApiSecurity_HmacReplayNonceRateLimitRoleAndIpAllowlist()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var creds = new DpapiCredentialStore(tmp.Path);
            var sec = new ApiSecurityService(repo, creds);
            var corr = new AccessCorrelationService(repo);
            var flow = new ParkingFlowService(repo, corr);
            var gw = new ApiGatewayProcessor(repo, sec, corr, flow);

            var full = sec.CreateApiClient("ERP Gate", ApiRole.Integration, requireHmac: true, rateLimitPerMinute: 2, allowedIps: "127.0.0.1");
            var reader = sec.CreateApiClient("Monitor", ApiRole.ReadOnly, requireHmac: true, rateLimitPerMinute: 10, allowedIps: "127.0.0.1");

            // Plain secrets must NEVER appear in SQLite api_clients or secrets.dat
            Assert.NotEqual(full.PlainApiKey, full.Client.KeyHashSha256);
            string rawSecrets = File.ReadAllText(creds.SecretsFilePath);
            Assert.DoesNotContain(full.PlainHmacSecret, rawSecrets);

            byte[] MakeBody(string reqId, string plate) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                requestId = reqId,
                licensePlate = plate,
                doorId = "Main Gate",
                command = "OPEN",
                timestamp = DateTime.UtcNow.ToString("O")
            }));

            Dictionary<string, string> Sign(CreatedApiCredentials c, string method, string path, byte[] body, string nonce, string? tsOverride = null)
            {
                string ts = tsOverride ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                string sig = ApiSecurityService.ComputeHmacSignatureHex(c.PlainHmacSecret, method, path, ts, nonce, body);
                return new Dictionary<string, string>
                {
                    ["X-API-Key"] = c.PlainApiKey,
                    ["X-SVA-Timestamp"] = ts,
                    ["X-SVA-Nonce"] = nonce,
                    ["X-SVA-Signature"] = sig
                };
            }

            // 1. Valid HMAC request -> 201 Created
            byte[] b1 = MakeBody("req-1", "35AA777");
            var h1 = Sign(full, "POST", "/api/v1/access/request", b1, "nonce-1");
            var res1 = gw.Handle("POST", "/api/v1/access/request", h1, b1, "127.0.0.1");
            Assert.Equal(201, res1.StatusCode);

            // 2. Replay same nonce -> 409 Conflict
            var replay = gw.Handle("POST", "/api/v1/access/request", h1, b1, "127.0.0.1");
            Assert.Equal(409, replay.StatusCode);

            // 3. Stale timestamp -> 401
            string staleTs = DateTimeOffset.UtcNow.AddMinutes(-15).ToUnixTimeSeconds().ToString();
            var hStale = Sign(full, "POST", "/api/v1/access/request", b1, "nonce-stale", staleTs);
            Assert.Equal(401, gw.Handle("POST", "/api/v1/access/request", hStale, b1, "127.0.0.1").StatusCode);

            // 4. Disallowed IP -> 403
            var hIp = Sign(full, "POST", "/api/v1/access/request", b1, "nonce-ip");
            Assert.Equal(403, gw.Handle("POST", "/api/v1/access/request", hIp, b1, "10.9.9.9").StatusCode);

            // 5. ReadOnly client attempting POST /api/v1/access/request -> 403
            var hRole = Sign(reader, "POST", "/api/v1/access/request", b1, "nonce-role");
            Assert.Equal(403, gw.Handle("POST", "/api/v1/access/request", hRole, b1, "127.0.0.1").StatusCode);

            // 6. Rate limit (2/min): 2nd ok, 3rd -> 429
            byte[] b2 = MakeBody("req-2", "44BB444");
            var h2 = Sign(full, "POST", "/api/v1/access/request", b2, "nonce-2");
            Assert.Equal(201, gw.Handle("POST", "/api/v1/access/request", h2, b2, "127.0.0.1").StatusCode);
            byte[] b3 = MakeBody("req-3", "55CC555");
            var h3 = Sign(full, "POST", "/api/v1/access/request", b3, "nonce-3");
            Assert.Equal(429, gw.Handle("POST", "/api/v1/access/request", h3, b3, "127.0.0.1").StatusCode);
        }

        [Fact]
        public void ApiCorrelationAndViolations_HandlesGrantWrongPlateMultipleUnauthorizedAndDoorTimeout()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var cam = MakeCamera("cam-1", CameraDirectionMode.EntryOnly);
            cam.CheckpointName = "Main Gate";
            repo.UpsertCamera(cam);

            var creds = new DpapiCredentialStore(tmp.Path);
            var sec = new ApiSecurityService(repo, creds);
            var corr = new AccessCorrelationService(repo);
            var flow = new ParkingFlowService(repo, corr);
            var gw = new ApiGatewayProcessor(repo, sec, corr, flow);

            var cli = sec.CreateApiClient("Local Test", ApiRole.Integration, requireHmac: false, rateLimitPerMinute: 100);
            var hdr = new Dictionary<string, string> { ["X-API-Key"] = cli.PlainApiKey };

            // 1. Access request + matching ANPR -> ACCESS_GRANTED
            byte[] req1 = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                requestId = "r-grant",
                licensePlate = "11 AA 111",
                doorId = "Main Gate",
                command = "OPEN",
                timestamp = DateTime.UtcNow.ToString("O")
            }));
            Assert.Equal(201, gw.Handle("POST", "/api/v1/access/request", hdr, req1).StatusCode);

            // Idempotency conflict with different plate
            byte[] reqConflict = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                requestId = "r-grant",
                licensePlate = "99 ZZ 999",
                doorId = "Main Gate",
                command = "OPEN",
                timestamp = DateTime.UtcNow.ToString("O")
            }));
            Assert.Equal(409, gw.Handle("POST", "/api/v1/access/request", hdr, reqConflict).StatusCode);

            // Door opened
            byte[] doorOpen = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { doorId = "Main Gate", requestId = "r-grant", kind = "OPENED", timestamp = DateTime.UtcNow.ToString("O") }));
            Assert.Equal(200, gw.Handle("POST", "/api/v1/doors/events", hdr, doorOpen).StatusCode);

            // Matching vehicle -> ACCESS_GRANTED, 0 violations
            byte[] anprOk = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { eventId = "e-ok", cameraId = "cam-1", licensePlate = "11AA111", direction = "ENTRY", confidence = 0.96, capturedAt = DateTime.UtcNow.ToString("O") }));
            Assert.Equal(201, gw.Handle("POST", "/api/v1/anpr/events", hdr, anprOk).StatusCode);
            Assert.Equal("ACCESS_GRANTED", repo.GetAccessRequest("r-grant")?.Status);
            Assert.Empty(repo.GetViolations());

            // Tailgating 2nd vehicle (outside 5s dedup window) -> MULTIPLE_VEHICLES violation
            byte[] anprMulti = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { eventId = "e-multi", cameraId = "cam-1", licensePlate = "22BB222", direction = "ENTRY", confidence = 0.92, capturedAt = DateTime.UtcNow.AddSeconds(10).ToString("O") }));
            Assert.Equal(201, gw.Handle("POST", "/api/v1/anpr/events", hdr, anprMulti).StatusCode);
            Assert.Contains(repo.GetViolations(), v => v.Kind == "MULTIPLE_VEHICLES");

            // Close r-grant & test unauthorized entry without request
            byte[] doorClose = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { doorId = "Main Gate", requestId = "r-grant", kind = "CLOSED", timestamp = DateTime.UtcNow.AddSeconds(15).ToString("O") }));
            Assert.Equal(200, gw.Handle("POST", "/api/v1/doors/events", hdr, doorClose).StatusCode);
            byte[] anprUnauth = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { eventId = "e-unauth", cameraId = "cam-1", licensePlate = "77XX777", direction = "ENTRY", confidence = 0.95, capturedAt = DateTime.UtcNow.AddSeconds(20).ToString("O") }));
            Assert.Equal(201, gw.Handle("POST", "/api/v1/anpr/events", hdr, anprUnauth).StatusCode);
            Assert.Contains(repo.GetViolations(), v => v.Kind == "UNAUTHORIZED_VEHICLE");

            // Door timeout -> DOOR_TIMEOUT violation
            byte[] req2 = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { requestId = "r-timeout", licensePlate = "33CC333", doorId = "Main Gate", command = "OPEN", timestamp = DateTime.UtcNow.AddSeconds(25).ToString("O") }));
            Assert.Equal(201, gw.Handle("POST", "/api/v1/access/request", hdr, req2).StatusCode);
            byte[] doorTo = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { doorId = "Main Gate", requestId = "r-timeout", kind = "TIMEOUT", timestamp = DateTime.UtcNow.AddSeconds(40).ToString("O") }));
            Assert.Equal(200, gw.Handle("POST", "/api/v1/doors/events", hdr, doorTo).StatusCode);
            Assert.Contains(repo.GetViolations(), v => v.Kind == "DOOR_TIMEOUT");
        }

        [Fact]
        public async Task ExternalOutboundApi_EnforcesHttpsSignsHmacAndImportsRequests()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var creds = new DpapiCredentialStore(tmp.Path);
            var corr = new AccessCorrelationService(repo);

            var badCfg = new OutboundApiConfig { BaseUrl = "http://insecure.local" };
            var ext = new ExternalApiClientService(repo, creds, corr);
            Assert.Throws<InvalidOperationException>(() => ext.SaveConfig(badCfg, "secret"));

            string? capturedSig = null;
            var mockSvc = new ExternalApiClientService(repo, creds, corr, (cfg, onCert) =>
            {
                onCert?.Invoke("AABB1122");
                return new HttpClient(new StubResponseHandler(req =>
                {
                    capturedSig = req.Headers.GetValues("X-SVA-Signature").FirstOrDefault();
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new
                        {
                            requests = new[]
                            {
                                new { requestId = "ext-101", licensePlate = "88 KK 888", doorId = "Main Gate", timestamp = DateTime.UtcNow.ToString("O") }
                            }
                        }), Encoding.UTF8, "application/json")
                    };
                }));
            });

            mockSvc.SaveConfig(new OutboundApiConfig
            {
                BaseUrl = "https://auth.example.local",
                SyncPath = "/api/v1/access/authorized",
                AuthMode = OutboundAuthMode.HmacSha256,
                Enabled = true
            }, "MyOutboundSecret!99");

            var syncRes = await mockSvc.SyncNowAsync();
            Assert.True(syncRes.Success);
            Assert.Equal(1, syncRes.ImportedRequests);
            Assert.False(string.IsNullOrEmpty(capturedSig));
            Assert.NotNull(repo.GetAccessRequest("ext-101"));
        }

        [Fact]
        public async Task LoopbackApiServer_RespondsOn127001_AndEnforcesAuth()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var creds = new DpapiCredentialStore(tmp.Path);
            var sec = new ApiSecurityService(repo, creds);
            var corr = new AccessCorrelationService(repo);
            var flow = new ParkingFlowService(repo, corr);
            var gw = new ApiGatewayProcessor(repo, sec, corr, flow);

            using var server = new LoopbackApiServer(gw);
            server.Start(0);
            Assert.True(server.IsRunning);

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };
            var health = await http.GetAsync("/api/v1/health");
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);

            var unauth = await http.GetAsync("/api/v1/dashboard");
            Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

            var cli = sec.CreateApiClient("LoopbackClient", ApiRole.ReadOnly, requireHmac: false);
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/dashboard");
            req.Headers.Add("X-API-Key", cli.PlainApiKey);
            var authed = await http.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, authed.StatusCode);
        }

        [Fact]
        public async Task HikvisionDualJsonParsing_HandlesJsonSearchAndJsonAlertStream()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);
            var creds = new DpapiCredentialStore(tmp.Path);
            var cam = MakeCamera("cam-json");
            repo.UpsertCamera(cam);
            creds.SetCameraPassword(cam.Id, "CamPass");

            var factory = new MockHikvisionHttpClientFactory((req, ct) =>
            {
                string path = req.RequestUri!.AbsolutePath;
                if (path == "/ISAPI/System/deviceInfo") return Task.FromResult(XmlResp(DeepinViewInfoXml));
                if (path == "/ISAPI/Traffic/capabilities") return Task.FromResult(XmlResp(TrafficCapsAuditXml));
                if (path.EndsWith("/licensePlateAuditData/search"))
                {
                    string json = JsonSerializer.Serialize(new
                    {
                        LicensePlateInfoList = new
                        {
                            responseStatusStrg = "OK",
                            totalMatches = 1,
                            LicensePlateInfo = new[] { new { id = "1", licensePlate = "35AA777", listType = "whiteList" } }
                        }
                    });
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(json, Encoding.UTF8, "application/json")
                    });
                }
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            });

            var isapi = new HikvisionIsapiService(factory);
            var res = await isapi.ReadPlateListAsync(cam, "CamPass", "whiteList");
            Assert.True(res.Success);
            Assert.Single(res.Entries);
            Assert.Equal("35AA777", res.Entries[0].NormalizedPlate);

            var sb = new StringBuilder();
            sb.Append("--boundary\r\n{\"EventNotificationAlert\":{\"UUID\":\"json-evt-1\",\"dateTime\":\"2026-12-21T09:00:00Z\",\"ANPR\":{\"licensePlate\":\"77 AA 777\",\"direction\":\"forward\",\"confidenceLevel\":95}}}\r\n");
            var blocks = AnprAlertParser.ExtractXmlBlocksFromStreamBuffer(sb).ToList();
            Assert.Single(blocks);
            Assert.True(AnprAlertParser.TryParseAlertPayload(blocks[0], out var alert));
            Assert.Equal("77AA777", alert!.NormalizedPlate);
        }

        [Fact]
        public void OperatorsAndDoorSeparation_EnforcesLastAdminGuardAndSeparatesCommandVsPhysical()
        {
            using var tmp = new TempTestDir();
            using var repo = new LocalRepository(tmp.Path);

            // Seeded administrator cannot be deleted when it is the last active admin
            var ops = repo.GetOperators();
            Assert.Single(ops);
            var initialAdmin = ops[0];
            Assert.Equal("Administrator", initialAdmin.RoleName);
            Assert.Throws<InvalidOperationException>(() => repo.DeleteOperator(initialAdmin.Id));

            // Add SecurityOperator + second Admin -> now initial Admin can be deactivated/deleted
            var opSec = new OperatorRecord { Username = "gateop", DisplayName = "Gate Guard", RoleName = "SecurityOperator", Active = true };
            repo.UpsertOperator(opSec);
            var opAdmin2 = new OperatorRecord { Username = "admin2", DisplayName = "Backup Admin", RoleName = "Administrator", Active = true };
            repo.UpsertOperator(opAdmin2);
            repo.DeleteOperator(initialAdmin.Id);
            Assert.Equal(2, repo.GetOperators(seedDefaultIfEmpty: false).Count);

            // Separate Door CommandStatus vs PhysicalStatus tracking
            var door = new DoorConfig { Id = "door-1", Name = "Barrier 1", Host = "10.0.0.20", CheckpointName = "Main Gate" };
            repo.UpsertDoor(door);
            var corr = new AccessCorrelationService(repo);
            corr.SubmitAccessRequest("req-door-sep", "35 AA 777", "Main Gate", "OPEN", DateTime.UtcNow, 60);
            var dAfterCmd = repo.GetDoors().Single();
            Assert.Equal("OPEN", dAfterCmd.CommandStatus);
            Assert.Equal("UNKNOWN", dAfterCmd.PhysicalStatus);

            corr.ProcessDoorEvent("door-1", "req-door-sep", "OPENED", DateTime.UtcNow);
            var dAfterPhys = repo.GetDoors().Single();
            Assert.Equal("OPEN", dAfterPhys.CommandStatus);
            Assert.Equal("OPENED", dAfterPhys.PhysicalStatus);
            Assert.True(repo.GetDoorEvents("door-1").Count >= 2);
        }

        [Fact]
        public async Task UpdateService_SupportsDirectExecutableAssetWithoutZipAndRestoreBackup()
        {
            using var tmp = new TempTestDir();
            string exeAssetPath = Path.Combine(tmp.Path, UpdateService.DirectExeAssetName);
            byte[] exePayload = Encoding.UTF8.GetBytes("DIRECT-EXE-NO-ZIP-V1.11");
            File.WriteAllBytes(exeAssetPath, exePayload);
            string shaUpper = Convert.ToHexString(SHA256.HashData(exePayload)).ToUpperInvariant();
            string checksums = $"{shaUpper}  {UpdateService.DirectExeAssetName}\n";

            string relJson = JsonSerializer.Serialize(new[]
            {
                new
                {
                    tag_name = "v1.11",
                    name = "v1.11",
                    draft = false,
                    prerelease = false,
                    body = "No-ZIP direct EXE",
                    html_url = "https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.11",
                    assets = new[]
                    {
                        new { name = UpdateService.DirectExeAssetName, browser_download_url = "https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/download/v1.11/SmartVehicleAccess.exe", size = (long)exePayload.Length },
                        new { name = UpdateService.WindowsAssetName, browser_download_url = "https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/download/v1.11/SmartVehicleAccess-Windows-x64.zip", size = 100L },
                        new { name = "SHA256SUMS.txt", browser_download_url = "https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/download/v1.11/SHA256SUMS.txt", size = (long)checksums.Length }
                    }
                }
            });

            var parsed = UpdateService.ParseBestStableRelease(relJson, new AppVersion(1, 10));
            Assert.NotNull(parsed);
            Assert.True(parsed!.IsNewerThanCurrent);
            Assert.Equal(UpdateService.DirectExeAssetName, parsed.WindowsAssetName);

            var stubAuth = new StubAuthenticodeVerifier(true, "CN=Smart Vehicle Access CI", "Valid test signature");
            var updater = new UpdateService(new HttpClient(), stubAuth);
            string extractDir = Path.Combine(tmp.Path, "staged");
            var ver = updater.VerifyPackage(exeAssetPath, checksums, null, extractDir);
            Assert.True(ver.IntegrityPassed);
            Assert.True(ver.PublisherAuthenticated);
            Assert.True(ver.CanAutoInstall);
            Assert.Equal(exePayload, File.ReadAllBytes(ver.ExtractedExePath!));

            // SQLite backup + restore verification
            string snapFile;
            using (var repo = new LocalRepository(tmp.Path))
            {
                repo.UpsertCamera(MakeCamera("cam-snap"));
                snapFile = repo.CreateBackupSnapshot("test");
                repo.DeleteCamera("cam-snap");
                Assert.Empty(repo.GetCameras());
                repo.RestoreBackupSnapshot(snapFile);
            }
            using (var restored = new LocalRepository(tmp.Path))
            {
                Assert.Single(restored.GetCameras());
            }
        }

        [Fact]
        public void DatabaseBootstrap_AutoCreatesSchemaDefaultsAndRecoversFromCorruption()
        {
            string freshDir = Path.Combine(Path.GetTempPath(), "sva-db-fresh-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var repo = new LocalRepository(freshDir))
                {
                    Assert.True(repo.LastBootstrapReport.CreatedNewDatabase);
                    Assert.False(repo.LastBootstrapReport.RecoveredFromCorruption);
                    Assert.True(repo.LastBootstrapReport.IntegrityOk);
                    Assert.Equal(18, repo.LastBootstrapReport.VerifiedTablesCount);
                    Assert.True(File.Exists(repo.DatabasePath));

                    var ops = repo.GetOperators(seedDefaultIfEmpty: false);
                    Assert.Contains(ops, o => o.Active && o.RoleName == "Administrator");
                    Assert.Equal(5, repo.GetSettings().DedupWindowSeconds);
                }

                // Corrupt DB file directly -> must quarantine corrupt file and auto-recreate cleanly
                string dbPath = Path.Combine(freshDir, "access.db");
                File.WriteAllText(dbPath, "NOT-A-VALID-SQLITE-HEADER-BYTES");
                using (var recovered = new LocalRepository(freshDir))
                {
                    Assert.True(recovered.LastBootstrapReport.RecoveredFromCorruption);
                    Assert.True(recovered.LastBootstrapReport.IntegrityOk);
                    Assert.NotNull(recovered.LastBootstrapReport.QuarantinedCorruptPath);
                    Assert.True(File.Exists(recovered.LastBootstrapReport.QuarantinedCorruptPath!));
                    Assert.Contains(recovered.GetAuditLogs(), a => a.Action == "DB_RECOVERED_CORRUPT");
                }
            }
            finally
            {
                if (Directory.Exists(freshDir)) Directory.Delete(freshDir, true);
            }
        }

        [Fact]
        public void DatabaseSelfHeal_RecreatesDroppedTablesColumnsIndexesAndMissingDefaultsWhilePreservingData()
        {
            using var tmp = new TempTestDir();
            using (var repo = new LocalRepository(tmp.Path))
            {
                var cam = MakeCamera("cam-preserve");
                repo.UpsertCamera(cam);
                new ParkingFlowService(repo).IngestAnprAlert(cam, new ParsedAnprAlert
                {
                    DeviceEventId = "evt-heal-1",
                    RawPlate = "77 NN 777",
                    NormalizedPlate = "77NN777",
                    CapturedAtUtc = DateTime.UtcNow,
                    RawDirection = "forward",
                    Confidence = 0.98
                });
                Assert.Equal(1, repo.GetParkingSummary().CurrentOccupancy);

                // Deliberately simulate missing tables, missing columns, missing settings, and missing parking_state row
                // EVEN WHILE schema_migrations already records versions 1..3
                repo.Database.Exec(@"
DROP TABLE IF EXISTS violations;
DROP TABLE IF EXISTS door_events;
DELETE FROM parking_state;
DELETE FROM app_settings WHERE key='dedup_window_seconds';
CREATE TABLE doors_legacy (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    host TEXT NOT NULL,
    checkpoint_name TEXT NOT NULL DEFAULT '',
    status TEXT NOT NULL DEFAULT '',
    created_at_utc TEXT NOT NULL,
    updated_at_utc TEXT NOT NULL
);
INSERT INTO doors_legacy(id, name, host, checkpoint_name, status, created_at_utc, updated_at_utc)
VALUES ('d-legacy', 'Gate Alpha', '10.0.0.50', '', '', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z');
DROP TABLE doors;
ALTER TABLE doors_legacy RENAME TO doors;
");
            }

            using (var repaired = new LocalRepository(tmp.Path))
            {
                var rep = repaired.LastBootstrapReport;
                Assert.True(rep.IntegrityOk);
                Assert.True(rep.HasRepairs);
                Assert.Contains("violations", rep.CreatedTables);
                Assert.Contains("door_events", rep.CreatedTables);
                Assert.Contains("doors.command_status", rep.AddedColumns);
                Assert.Contains("doors.physical_status", rep.AddedColumns);
                Assert.Contains("app_settings.dedup_window_seconds", rep.FilledDefaults);
                Assert.Contains(rep.FilledDefaults, d => d.StartsWith("parking_state(", StringComparison.Ordinal));
                Assert.True(rep.RowsRepaired >= 1);

                // Existing data preserved + door checkpoint_name backfilled + parking occupancy recalculated from passages
                Assert.Single(repaired.GetCameras());
                Assert.Equal(1, repaired.GetParkingSummary().CurrentOccupancy);
                var legDoor = repaired.GetDoors().Single(d => d.Id == "d-legacy");
                Assert.Equal("Gate Alpha", legDoor.CheckpointName);
                Assert.Equal("IDLE", legDoor.CommandStatus);
                Assert.Equal("UNKNOWN", legDoor.PhysicalStatus);
            }
        }
    }
}
