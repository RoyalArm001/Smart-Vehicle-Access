using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SmartVehicleAccess.Core.Storage;

namespace SmartVehicleAccess.Core.Services
{
    public sealed class AppVersion : IComparable<AppVersion>, IEquatable<AppVersion>
    {
        public int Major { get; }
        public int Minor { get; }
        public int Build { get; }
        public int Revision { get; }
        public string Raw { get; }

        public AppVersion(int major, int minor, int build = 0, int revision = 0, string? raw = null)
        {
            Major = major;
            Minor = minor;
            Build = build;
            Revision = revision;
            Raw = raw ?? $"v{major}.{minor}";
        }

        public static bool TryParse(string? input, out AppVersion version)
        {
            version = new AppVersion(0, 0);
            if (string.IsNullOrWhiteSpace(input)) return false;

            string clean = input.Trim();
            if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                clean = clean.Substring(1);
            }
            int dash = clean.IndexOf('-');
            if (dash >= 0) clean = clean.Substring(0, dash);

            string[] parts = clean.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts.Length > 4) return false;

            int[] nums = new int[4];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], out int val) || val < 0) return false;
                nums[i] = val;
            }

            version = new AppVersion(nums[0], nums[1], nums[2], nums[3], input.Trim());
            return true;
        }

        public int CompareTo(AppVersion? other)
        {
            if (other is null) return 1;
            int c = Major.CompareTo(other.Major);
            if (c != 0) return c;
            c = Minor.CompareTo(other.Minor);
            if (c != 0) return c;
            c = Build.CompareTo(other.Build);
            if (c != 0) return c;
            return Revision.CompareTo(other.Revision);
        }

        public bool Equals(AppVersion? other) => other != null && CompareTo(other) == 0;
        public override bool Equals(object? obj) => obj is AppVersion v && Equals(v);
        public override int GetHashCode() => HashCode.Combine(Major, Minor, Build, Revision);
        public static bool operator >(AppVersion a, AppVersion b) => a.CompareTo(b) > 0;
        public static bool operator <(AppVersion a, AppVersion b) => a.CompareTo(b) < 0;
        public static bool operator >=(AppVersion a, AppVersion b) => a.CompareTo(b) >= 0;
        public static bool operator <=(AppVersion a, AppVersion b) => a.CompareTo(b) <= 0;
        public override string ToString() => $"v{Major}.{Minor}" + (Build > 0 || Revision > 0 ? $".{Build}" : "");
    }

    public sealed class UpdateReleaseInfo
    {
        public string TagName { get; init; } = string.Empty;
        public AppVersion Version { get; init; } = new AppVersion(0, 0);
        public string Title { get; init; } = string.Empty;
        public string ReleaseNotes { get; init; } = string.Empty;
        public string HtmlUrl { get; init; } = string.Empty;
        public string WindowsAssetName { get; init; } = string.Empty;
        public string WindowsAssetUrl { get; init; } = string.Empty;
        public long WindowsAssetSize { get; init; }
        public string? ChecksumsAssetUrl { get; init; }
        public string? SignatureAssetUrl { get; init; }
        public bool IsNewerThanCurrent { get; init; }
    }

    public sealed class UpdateCheckResult
    {
        public bool Success { get; init; }
        public AppVersion CurrentVersion { get; init; } = new AppVersion(1, 0);
        public UpdateReleaseInfo? LatestRelease { get; init; }
        public bool UpdateAvailable { get; init; }
        public string Message { get; init; } = string.Empty;
    }

    public sealed class UpdateVerificationResult
    {
        public bool IntegrityPassed { get; init; }
        public bool PublisherAuthenticated { get; init; }
        public bool CanAutoInstall { get; init; }
        public bool MissingSigningKeySetup { get; init; }
        public string ComputedSha256 { get; init; } = string.Empty;
        public string? ExpectedSha256 { get; init; }
        public string? ExtractedExePath { get; init; }
        public string StatusMessage { get; init; } = string.Empty;
        public string? SetupInstructions { get; init; }
    }

    public sealed class UpdateDownloadProgress
    {
        public long BytesReceived { get; init; }
        public long? TotalBytes { get; init; }
        public double? Percentage => TotalBytes > 0 ? Math.Round(BytesReceived * 100.0 / TotalBytes.Value, 1) : null;
    }

    public sealed class UpdateApplyResult
    {
        public bool Success { get; init; }
        public bool RolledBack { get; init; }
        public string Message { get; init; } = string.Empty;
        public string? BackupZipOrExe { get; init; }
        public string? DataSnapshotPath { get; init; }
    }

    public interface IAuthenticodeVerifier
    {
        bool VerifyExecutable(string exePath, out string? signerSubject, out string reason);
    }

    public sealed class WindowsAuthenticodeVerifier : IAuthenticodeVerifier
    {
        private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 = new Guid("{00AAC56B-CD44-11d0-8CC2-00C04FC295EE}");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, ref WINTRUST_DATA pWVTData);

        public bool VerifyExecutable(string exePath, out string? signerSubject, out string reason)
        {
            signerSubject = null;
            if (!File.Exists(exePath))
            {
                reason = "Executable does not exist.";
                return false;
            }

            try
            {
                var fileInfo = new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                    pcwszFilePath = exePath,
                    hFile = IntPtr.Zero,
                    pgKnownSubject = IntPtr.Zero
                };

                IntPtr pFileInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
                try
                {
                    Marshal.StructureToPtr(fileInfo, pFileInfo, false);
                    var data = new WINTRUST_DATA
                    {
                        cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                        dwUIChoice = 2, // WTD_UI_NONE
                        fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                        dwUnionChoice = 1, // WTD_CHOICE_FILE
                        pFile = pFileInfo,
                        dwStateAction = 0 // WTD_STATEACTION_IGNORE
                    };

                    uint hr = WinVerifyTrust(IntPtr.Zero, WINTRUST_ACTION_GENERIC_VERIFY_V2, ref data);
                    if (hr != 0)
                    {
                        reason = $"WinVerifyTrust failed (0x{hr:X8}): file is unsigned or untrusted.";
                        return false;
                    }

#pragma warning disable SYSLIB0057
                    using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(exePath));
#pragma warning restore SYSLIB0057
                    signerSubject = cert.Subject;
                    reason = $"Valid Authenticode signature ({signerSubject}).";
                    return true;
                }
                finally
                {
                    Marshal.FreeHGlobal(pFileInfo);
                }
            }
            catch (Exception ex)
            {
                reason = $"Authenticode check error: {ex.Message}";
                return false;
            }
        }
    }

    public sealed class UpdateService
    {
        public const string OfficialOwner = "RoyalArm001";
        public const string OfficialRepo = "Smart-Vehicle-Access";
        public const string OfficialRepoWebUrl = "https://github.com/RoyalArm001/Smart-Vehicle-Access";
        public const string OfficialBranchRef = "refs/heads/main";
        public const string OfficialReleasesApiUrl = "https://api.github.com/repos/RoyalArm001/Smart-Vehicle-Access/releases";
        public const string OfficialReleasesWebUrl = "https://github.com/RoyalArm001/Smart-Vehicle-Access/releases";
        public const string WindowsAssetName = "SmartVehicleAccess-Windows-x64.zip";
        public const string DirectExeAssetName = "SmartVehicleAccess.exe";

        private readonly HttpClient _http;
        private readonly IAuthenticodeVerifier _authenticode;
        private readonly GitHubAttestationVerifier _attestationVerifier;
        private readonly string? _trustedManifestPublicKeyPem;
        private readonly string? _trustedPublisherSubjectSubstring;

        public UpdateService(
            HttpClient? httpClient = null,
            IAuthenticodeVerifier? authenticodeVerifier = null,
            string? trustedManifestPublicKeyPem = null,
            string? trustedPublisherSubjectSubstring = null,
            GitHubAttestationVerifier? attestationVerifier = null)
        {
            _http = httpClient ?? CreateDefaultHttpClient();
            _authenticode = authenticodeVerifier ?? new WindowsAuthenticodeVerifier();
            _attestationVerifier = attestationVerifier ?? new GitHubAttestationVerifier();
            _trustedManifestPublicKeyPem = trustedManifestPublicKeyPem;
            _trustedPublisherSubjectSubstring = trustedPublisherSubjectSubstring;
        }

        private static HttpClient CreateDefaultHttpClient()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                UseProxy = true
            };
            var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SmartVehicleAccess-Updater/1.0");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public static bool IsOfficialDownloadUrl(string? url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;

            if (string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
            {
                return uri.AbsolutePath.StartsWith($"/{OfficialOwner}/{OfficialRepo}/releases/", StringComparison.OrdinalIgnoreCase);
            }

            if (string.Equals(uri.Host, "objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Host, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(string currentVersionText, CancellationToken ct = default)
        {
            if (!AppVersion.TryParse(currentVersionText, out var currentVersion))
            {
                currentVersion = new AppVersion(1, 0);
            }

            try
            {
                using var metadataCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                metadataCts.CancelAfter(TimeSpan.FromSeconds(15));
                using var resp = await _http.GetAsync(OfficialReleasesApiUrl, metadataCts.Token).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                string json = await resp.Content.ReadAsStringAsync(metadataCts.Token).ConfigureAwait(false);

                UpdateReleaseInfo? best = ParseBestStableRelease(json, currentVersion);
                if (best is null)
                {
                    return new UpdateCheckResult
                    {
                        Success = true,
                        CurrentVersion = currentVersion,
                        UpdateAvailable = false,
                        Message = "No stable Windows x64 releases found on RoyalArm001/Smart-Vehicle-Access."
                    };
                }

                return new UpdateCheckResult
                {
                    Success = true,
                    CurrentVersion = currentVersion,
                    LatestRelease = best,
                    UpdateAvailable = best.IsNewerThanCurrent,
                    Message = best.IsNewerThanCurrent
                        ? $"Update available: {best.TagName} (current: {currentVersion})."
                        : $"Application is up to date ({currentVersion}, latest stable: {best.TagName})."
                };
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    Success = false,
                    CurrentVersion = currentVersion,
                    UpdateAvailable = false,
                    Message = $"Update check failed: {ex.Message}"
                };
            }
        }

        public static UpdateReleaseInfo? ParseBestStableRelease(string releasesJson, AppVersion currentVersion)
        {
            using JsonDocument doc = JsonDocument.Parse(releasesJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;

            UpdateReleaseInfo? best = null;
            foreach (JsonElement rel in doc.RootElement.EnumerateArray())
            {
                bool draft = rel.TryGetProperty("draft", out var dr) && dr.GetBoolean();
                bool prerelease = rel.TryGetProperty("prerelease", out var pr) && pr.GetBoolean();
                if (draft || prerelease) continue;

                string tag = rel.TryGetProperty("tag_name", out var tg) ? tg.GetString() ?? "" : "";
                if (!AppVersion.TryParse(tag, out var parsedVer)) continue;

                if (!rel.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;

                string? winUrl = null;
                long winSize = 0;
                string? exeUrl = null;
                long exeSize = 0;
                string? checksumUrl = null;
                string? sigUrl = null;

                foreach (JsonElement asset in assets.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";
                    string url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
                    long size = asset.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
                    if (!IsOfficialDownloadUrl(url)) continue;

                    if (string.Equals(name, DirectExeAssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        exeUrl = url;
                        exeSize = size;
                    }
                    else if (string.Equals(name, WindowsAssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        winUrl = url;
                        winSize = size;
                    }
                    else if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        checksumUrl = url;
                    }
                    else if (string.Equals(name, "SHA256SUMS.txt.sig", StringComparison.OrdinalIgnoreCase))
                    {
                        sigUrl = url;
                    }
                }

                string? chosenAssetName = !string.IsNullOrEmpty(exeUrl) ? DirectExeAssetName : (!string.IsNullOrEmpty(winUrl) ? WindowsAssetName : null);
                string? chosenUrl = !string.IsNullOrEmpty(exeUrl) ? exeUrl : winUrl;
                long chosenSize = !string.IsNullOrEmpty(exeUrl) ? exeSize : winSize;
                if (string.IsNullOrEmpty(chosenUrl) || string.IsNullOrEmpty(chosenAssetName)) continue;

                if (best is null || parsedVer > best.Version)
                {
                    best = new UpdateReleaseInfo
                    {
                        TagName = tag,
                        Version = parsedVer,
                        Title = rel.TryGetProperty("name", out var nmEl) ? nmEl.GetString() ?? tag : tag,
                        ReleaseNotes = rel.TryGetProperty("body", out var bdEl) ? bdEl.GetString() ?? "" : "",
                        HtmlUrl = rel.TryGetProperty("html_url", out var hEl) ? hEl.GetString() ?? OfficialReleasesWebUrl : OfficialReleasesWebUrl,
                        WindowsAssetName = chosenAssetName,
                        WindowsAssetUrl = chosenUrl,
                        WindowsAssetSize = chosenSize,
                        ChecksumsAssetUrl = checksumUrl,
                        SignatureAssetUrl = sigUrl,
                        IsNewerThanCurrent = parsedVer > currentVersion
                    };
                }
            }

            return best;
        }

        public async Task<(string ZipPath, string ChecksumsText, byte[]? SignatureBytes)> DownloadReleaseAssetsAsync(
            UpdateReleaseInfo release,
            string stagingDirectory,
            IProgress<UpdateDownloadProgress>? progress = null,
            CancellationToken ct = default)
        {
            if (!IsOfficialDownloadUrl(release.WindowsAssetUrl))
            {
                throw new InvalidOperationException("Rejected non-official download URL.");
            }
            if (string.IsNullOrEmpty(release.ChecksumsAssetUrl) || !IsOfficialDownloadUrl(release.ChecksumsAssetUrl))
            {
                throw new InvalidOperationException("Release does not include an official SHA256SUMS.txt integrity manifest.");
            }

            Directory.CreateDirectory(stagingDirectory);
            string fileName = string.IsNullOrWhiteSpace(release.WindowsAssetName) ? WindowsAssetName : release.WindowsAssetName;
            string zipPath = Path.Combine(stagingDirectory, fileName);

            using (var resp = await _http.GetAsync(release.WindowsAssetUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long? totalBytes = resp.Content.Headers.ContentLength ?? (release.WindowsAssetSize > 0 ? release.WindowsAssetSize : null);
                using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var output = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None);

                byte[] buffer = new byte[81920];
                long totalRead = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
                    totalRead += read;
                    progress?.Report(new UpdateDownloadProgress { BytesReceived = totalRead, TotalBytes = totalBytes });
                }
            }

            string checksumsText = await _http.GetStringAsync(release.ChecksumsAssetUrl, ct).ConfigureAwait(false);
            byte[]? signatureBytes = null;
            if (!string.IsNullOrEmpty(release.SignatureAssetUrl) && IsOfficialDownloadUrl(release.SignatureAssetUrl))
            {
                signatureBytes = await _http.GetByteArrayAsync(release.SignatureAssetUrl, ct).ConfigureAwait(false);
            }

            return (zipPath, checksumsText, signatureBytes);
        }

        public async Task<UpdateVerificationResult> VerifyPackageWithAttestationAsync(
            string zipPath,
            string checksumsText,
            byte[]? manifestSignatureBytes,
            string extractDirectory,
            CancellationToken ct = default)
        {
            UpdateVerificationResult local = VerifyPackage(zipPath, checksumsText, manifestSignatureBytes, extractDirectory);
            if (!local.IntegrityPassed || local.PublisherAuthenticated)
            {
                return local;
            }

            try
            {
                var att = await _attestationVerifier.FetchAndVerifyAsync(
                    _http, OfficialOwner, OfficialRepo, local.ComputedSha256, OfficialBranchRef, ct).ConfigureAwait(false);

                if (att.Verified)
                {
                    return new UpdateVerificationResult
                    {
                        IntegrityPassed = true,
                        PublisherAuthenticated = true,
                        CanAutoInstall = true,
                        MissingSigningKeySetup = false,
                        ComputedSha256 = local.ComputedSha256,
                        ExpectedSha256 = local.ExpectedSha256,
                        ExtractedExePath = local.ExtractedExePath,
                        StatusMessage = $"SHA-256 verified ({local.ComputedSha256}) · {att.Message}"
                    };
                }

                return new UpdateVerificationResult
                {
                    IntegrityPassed = true,
                    PublisherAuthenticated = false,
                    CanAutoInstall = false,
                    MissingSigningKeySetup = local.MissingSigningKeySetup,
                    ComputedSha256 = local.ComputedSha256,
                    ExpectedSha256 = local.ExpectedSha256,
                    ExtractedExePath = local.ExtractedExePath,
                    StatusMessage = $"{local.StatusMessage} GitHub attestation check: {att.Message}",
                    SetupInstructions = local.SetupInstructions
                };
            }
            catch (Exception ex)
            {
                return new UpdateVerificationResult
                {
                    IntegrityPassed = true,
                    PublisherAuthenticated = false,
                    CanAutoInstall = false,
                    MissingSigningKeySetup = local.MissingSigningKeySetup,
                    ComputedSha256 = local.ComputedSha256,
                    ExpectedSha256 = local.ExpectedSha256,
                    ExtractedExePath = local.ExtractedExePath,
                    StatusMessage = $"{local.StatusMessage} (GitHub attestation check error: {ex.Message})",
                    SetupInstructions = local.SetupInstructions
                };
            }
        }

        public UpdateVerificationResult VerifyPackage(
            string zipPath,
            string checksumsText,
            byte[]? manifestSignatureBytes,
            string extractDirectory)
        {
            if (!File.Exists(zipPath))
            {
                return new UpdateVerificationResult
                {
                    IntegrityPassed = false,
                    PublisherAuthenticated = false,
                    CanAutoInstall = false,
                    StatusMessage = "Downloaded package file is missing."
                };
            }

            // 1. Verify SHA-256 against SHA256SUMS.txt
            string packageName = Path.GetFileName(zipPath);
            string? expectedHash = ParseSha256ForFile(checksumsText, packageName)
                ?? ParseSha256ForFile(checksumsText, WindowsAssetName);
            if (string.IsNullOrEmpty(expectedHash))
            {
                return new UpdateVerificationResult
                {
                    IntegrityPassed = false,
                    PublisherAuthenticated = false,
                    CanAutoInstall = false,
                    StatusMessage = $"SHA256SUMS.txt does not contain an entry for {packageName}."
                };
            }

            string computedHash;
            using (var fs = File.OpenRead(zipPath))
            {
                computedHash = Convert.ToHexString(SHA256.HashData(fs)).ToUpperInvariant();
            }

            if (!string.Equals(computedHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                return new UpdateVerificationResult
                {
                    IntegrityPassed = false,
                    PublisherAuthenticated = false,
                    CanAutoInstall = false,
                    ComputedSha256 = computedHash,
                    ExpectedSha256 = expectedHash,
                    StatusMessage = $"Integrity verification failed: SHA-256 mismatch (expected {expectedHash}, got {computedHash}). Package rejected."
                };
            }

            // 2. Stage binary: support standalone un-archived .exe directly as well as legacy .zip archives
            if (Directory.Exists(extractDirectory)) Directory.Delete(extractDirectory, true);
            Directory.CreateDirectory(extractDirectory);
            string? exePath;
            if (zipPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                exePath = Path.Combine(extractDirectory, DirectExeAssetName);
                File.Copy(zipPath, exePath, overwrite: true);
            }
            else
            {
                ZipFile.ExtractToDirectory(zipPath, extractDirectory);
                exePath = Directory.GetFiles(extractDirectory, DirectExeAssetName, SearchOption.AllDirectories).FirstOrDefault();
            }
            if (exePath is null)
            {
                return new UpdateVerificationResult
                {
                    IntegrityPassed = false,
                    PublisherAuthenticated = false,
                    CanAutoInstall = false,
                    ComputedSha256 = computedHash,
                    ExpectedSha256 = expectedHash,
                    StatusMessage = "Package does not contain SmartVehicleAccess.exe."
                };
            }

            // 3. Publisher authenticity check: (A) signed manifest with trusted public key OR (B) Authenticode
            if (!string.IsNullOrWhiteSpace(_trustedManifestPublicKeyPem) && manifestSignatureBytes != null && manifestSignatureBytes.Length > 0)
            {
                bool sigOk = VerifyRsaManifestSignature(checksumsText, manifestSignatureBytes, _trustedManifestPublicKeyPem);
                if (!sigOk)
                {
                    return new UpdateVerificationResult
                    {
                        IntegrityPassed = true,
                        PublisherAuthenticated = false,
                        CanAutoInstall = false,
                        ComputedSha256 = computedHash,
                        ExpectedSha256 = expectedHash,
                        ExtractedExePath = exePath,
                        StatusMessage = "Manifest signature verification failed (invalid or tampered signature). Automated installation blocked."
                    };
                }

                return new UpdateVerificationResult
                {
                    IntegrityPassed = true,
                    PublisherAuthenticated = true,
                    CanAutoInstall = true,
                    ComputedSha256 = computedHash,
                    ExpectedSha256 = expectedHash,
                    ExtractedExePath = exePath,
                    StatusMessage = "SHA-256 integrity and RSA-SHA256 publisher manifest signature verified."
                };
            }

            if (_authenticode.VerifyExecutable(exePath, out string? signerSubject, out string authReason))
            {
                bool subjectMatch = string.IsNullOrWhiteSpace(_trustedPublisherSubjectSubstring)
                    || (signerSubject != null && signerSubject.Contains(_trustedPublisherSubjectSubstring, StringComparison.OrdinalIgnoreCase));
                if (!subjectMatch)
                {
                    return new UpdateVerificationResult
                    {
                        IntegrityPassed = true,
                        PublisherAuthenticated = false,
                        CanAutoInstall = false,
                        ComputedSha256 = computedHash,
                        ExpectedSha256 = expectedHash,
                        ExtractedExePath = exePath,
                        StatusMessage = $"Authenticode signer '{signerSubject}' does not match trusted publisher policy."
                    };
                }

                return new UpdateVerificationResult
                {
                    IntegrityPassed = true,
                    PublisherAuthenticated = true,
                    CanAutoInstall = true,
                    ComputedSha256 = computedHash,
                    ExpectedSha256 = expectedHash,
                    ExtractedExePath = exePath,
                    StatusMessage = authReason
                };
            }

            // 4. Integrity passed, but no signing key/certificate is attached yet -> block automatic execution and provide clear guidance
            return new UpdateVerificationResult
            {
                IntegrityPassed = true,
                PublisherAuthenticated = false,
                CanAutoInstall = false,
                MissingSigningKeySetup = true,
                ComputedSha256 = computedHash,
                ExpectedSha256 = expectedHash,
                ExtractedExePath = exePath,
                StatusMessage = $"SHA-256 verified ({computedHash}), but publisher authenticity is unverified ({authReason}). Unverified binaries are never executed automatically.",
                SetupInstructions = "To enable one-click automated updates: (1) Sign SmartVehicleAccess.exe with an Authenticode certificate in .github/workflows/release.yml OR sign SHA256SUMS.txt into SHA256SUMS.txt.sig using an RSA private key stored in GitHub Secrets, and (2) embed the trusted public key / publisher subject in UpdateService. Meanwhile, download manually from the official Releases page."
            };
        }

        public static string? ParseSha256ForFile(string checksumsText, string fileName)
        {
            foreach (string rawLine in checksumsText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line)) continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    string hash = parts[0].Trim();
                    string file = parts[^1].Trim().TrimStart('*');
                    if (string.Equals(Path.GetFileName(file), fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        return hash.ToUpperInvariant();
                    }
                }
            }
            return null;
        }

        public static bool VerifyRsaManifestSignature(string checksumsText, byte[] signatureBytes, string publicKeyPem)
        {
            try
            {
                using RSA rsa = RSA.Create();
                rsa.ImportFromPem(publicKeyPem.AsSpan());
                byte[] data = Encoding.UTF8.GetBytes(checksumsText);
                return rsa.VerifyData(data, signatureBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
            catch
            {
                return false;
            }
        }

        public static string CreatePreUpdateSnapshot(LocalRepository repo, string targetVersion)
        {
            string snapshotDir = Path.Combine(repo.BackupsDirectory, $"pre-update-{targetVersion}-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}");
            Directory.CreateDirectory(snapshotDir);
            string dbBackupPath = Path.Combine(snapshotDir, "access.db");
            repo.Database.CreateBackup(dbBackupPath);

            string secretsPath = Path.Combine(repo.DataDirectory, "secrets.dat");
            if (File.Exists(secretsPath))
            {
                File.Copy(secretsPath, Path.Combine(snapshotDir, "secrets.dat"), overwrite: true);
            }
            if (File.Exists(repo.LegacyXmlPath))
            {
                File.Copy(repo.LegacyXmlPath, Path.Combine(snapshotDir, "desktop.xml"), overwrite: true);
            }
            return snapshotDir;
        }

        /// <summary>
        /// Swaps the current executable with a verified replacement, executes startup/migration health check,
        /// and automatically rolls back BOTH the executable and local SQLite/DPAPI/settings snapshot on failure.
        /// </summary>
        public static UpdateApplyResult ApplyVerifiedUpdateWithRollback(
            string currentExePath,
            string verifiedNewExePath,
            string dataDirectory,
            string currentVersion,
            string targetVersion,
            Func<string, bool> postUpdateHealthCheck)
        {
            if (!File.Exists(currentExePath)) throw new FileNotFoundException("Current executable missing.", currentExePath);
            if (!File.Exists(verifiedNewExePath)) throw new FileNotFoundException("Verified update executable missing.", verifiedNewExePath);

            string snapshotDir;
            string databasePath;
            using (var repo = new LocalRepository(dataDirectory))
            {
                databasePath = repo.DatabasePath;
                snapshotDir = CreatePreUpdateSnapshot(repo, targetVersion);
            }

            string backupExePath = currentExePath + ".bak";
            File.Copy(currentExePath, backupExePath, overwrite: true);

            try
            {
                File.Copy(verifiedNewExePath, currentExePath, overwrite: true);
                bool healthy = postUpdateHealthCheck(currentExePath);
                if (!healthy)
                {
                    throw new InvalidOperationException("Post-update startup or database migration verification returned failure.");
                }

                using (var repoAfter = new LocalRepository(dataDirectory))
                {
                    repoAfter.AddUpdateHistory(currentVersion, targetVersion, "APPLIED", $"Snapshot={snapshotDir}");
                }
                return new UpdateApplyResult
                {
                    Success = true,
                    RolledBack = false,
                    Message = $"Updated to {targetVersion} and verified startup & migrations.",
                    BackupZipOrExe = backupExePath,
                    DataSnapshotPath = snapshotDir
                };
            }
            catch (Exception ex)
            {
                File.Copy(backupExePath, currentExePath, overwrite: true);
                RestoreDataSnapshot(snapshotDir, dataDirectory, databasePath);

                try
                {
                    using var repoRollback = new LocalRepository(dataDirectory);
                    repoRollback.AddUpdateHistory(currentVersion, targetVersion, "ROLLED_BACK", ex.Message);
                }
                catch { /* best effort */ }

                return new UpdateApplyResult
                {
                    Success = false,
                    RolledBack = true,
                    Message = $"Update failed and rolled back to {currentVersion}: {ex.Message}",
                    BackupZipOrExe = backupExePath,
                    DataSnapshotPath = snapshotDir
                };
            }
        }

        public static void RestoreDataSnapshot(string snapshotDir, string dataDirectory, string databasePath)
        {
            foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
            {
                string sidecar = databasePath + suffix;
                if (File.Exists(sidecar)) File.Delete(sidecar);
            }

            string dbSnap = Path.Combine(snapshotDir, "access.db");
            if (File.Exists(dbSnap))
            {
                File.Copy(dbSnap, databasePath, overwrite: true);
            }
            string secretsSnap = Path.Combine(snapshotDir, "secrets.dat");
            if (File.Exists(secretsSnap))
            {
                File.Copy(secretsSnap, Path.Combine(dataDirectory, "secrets.dat"), overwrite: true);
            }
            string xmlSnap = Path.Combine(snapshotDir, "desktop.xml");
            if (File.Exists(xmlSnap))
            {
                File.Copy(xmlSnap, Path.Combine(dataDirectory, "desktop.xml"), overwrite: true);
            }
        }

        /// <summary>
        /// Generates a detached PowerShell update helper that runs outside the running EXE process,
        /// replaces SmartVehicleAccess.exe, launches --post-update-verify, rolls back if it fails,
        /// and relaunches the desktop application.
        /// </summary>
        public static string BuildDetachedUpdaterScript(
            int parentProcessId,
            string currentExePath,
            string verifiedNewExePath,
            string dataDirectory,
            string snapshotDir)
        {
            string q(string s) => "'" + s.Replace("'", "''") + "'";
            return $@"$ErrorActionPreference = 'Stop'
$pidToWait = {parentProcessId}
$exe = {q(currentExePath)}
$newExe = {q(verifiedNewExePath)}
$bak = $exe + '.bak'
$dataDir = {q(dataDirectory)}
$snapDir = {q(snapshotDir)}
for ($i = 0; $i -lt 40; $i++) {{
    if (-not (Get-Process -Id $pidToWait -ErrorAction SilentlyContinue)) {{ break }}
    Start-Sleep -Milliseconds 250
}}
Copy-Item -LiteralPath $exe -Destination $bak -Force
try {{
    Copy-Item -LiteralPath $newExe -Destination $exe -Force
    $verify = Start-Process -FilePath $exe -ArgumentList '--post-update-verify' -Wait -PassThru -WindowStyle Hidden
    if ($verify.ExitCode -ne 0) {{ throw ('Post-update verification failed with exit code ' + $verify.ExitCode) }}
    Start-Process -FilePath $exe
}} catch {{
    Copy-Item -LiteralPath $bak -Destination $exe -Force
    Remove-Item -LiteralPath (Join-Path $dataDir 'access.db-wal') -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $dataDir 'access.db-shm') -Force -ErrorAction SilentlyContinue
    if (Test-Path (Join-Path $snapDir 'access.db')) {{ Copy-Item -LiteralPath (Join-Path $snapDir 'access.db') -Destination (Join-Path $dataDir 'access.db') -Force }}
    if (Test-Path (Join-Path $snapDir 'secrets.dat')) {{ Copy-Item -LiteralPath (Join-Path $snapDir 'secrets.dat') -Destination (Join-Path $dataDir 'secrets.dat') -Force }}
    Start-Process -FilePath $exe -ArgumentList '--post-rollback'
}}
";
        }
    }
}
