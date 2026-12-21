# Smart Vehicle Access

<div align="center">
  <img src="src/Desktop/svg/Brand.svg" width="92" height="92" alt="Smart Vehicle Access">
  <p><strong>Система контроля въезда автомобилей и учёта оборудования для Windows</strong></p>
  <a href="https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/latest"><img alt="Release" src="https://img.shields.io/github/v/release/RoyalArm001/Smart-Vehicle-Access?style=for-the-badge&color=2864ee"></a>
  <a href="https://github.com/RoyalArm001/Smart-Vehicle-Access/tags"><img alt="Source" src="https://img.shields.io/github/v/tag/RoyalArm001/Smart-Vehicle-Access?label=source&style=for-the-badge&color=2864ee"></a>
  <a href="https://github.com/RoyalArm001/Smart-Vehicle-Access/actions/workflows/release.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/RoyalArm001/Smart-Vehicle-Access/release.yml?branch=main&label=CI&style=for-the-badge"></a>
  <img alt="C# WPF" src="https://img.shields.io/badge/C%23-WPF-6555bf?style=for-the-badge">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-6938b9?style=for-the-badge">
  <img alt="Windows x64" src="https://img.shields.io/badge/Windows-x64-1477ca?style=for-the-badge">
  <p><strong><a href="https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/latest/download/SmartVehicleAccess.exe">Скачать SmartVehicleAccess.exe напрямую (без ZIP)</a> · <a href="https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/latest/download/SmartVehicleAccess-Windows-x64.zip">Скачать архив Windows</a> · <a href="https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/latest/download/SmartVehicleAccess-Source.zip">Скачать проект Visual Studio</a></strong></p>
  <a href="https://github.com/RoyalArm001/Smart-Vehicle-Access/releases">GitHub Releases</a> · <a href="CHANGELOG.md">Changelog</a> · <a href="prompts">AI development history</a>
</div>

---

Запустите <code>SmartVehicleAccess.exe</code> напрямую (или распакуйте архив Windows) или соберите финальную распакованную папку без ZIP командой <code>./release.ps1 -NoZip</code>. Для редактирования скачайте проект и откройте <code>SmartVehicleAccess.sln</code>.

Each successful push to main runs automated checks (`tools/Quality/check.py`, `dotnet test`, and `--check`) and produces a versioned release. The first-parent commit count since `v1.4` determines the minor version. Verify downloads against `SHA256SUMS.txt` in the release.

Smart Vehicle Access is a native Windows application for managing vehicle entry at controlled sites. The desktop client is written in **C#** using **WPF** on **.NET 10** (`win-x64`) and runs natively without a browser, Node.js, or a localhost web server.

## Architecture & Implemented Capabilities

- **Core Services (`src/Core`, `SmartVehicleAccess.Core`)**:
  - **SQLite Persistence (`winsqlite3.dll`)**: Versioned schema migrations (`access.db` under `%LOCALAPPDATA%\Smart Vehicle Access`) storing cameras, doors, per-camera plates, idempotent ANPR passages, parking occupancy state, connection outages, settings, audit logs, and update history. Legacy `desktop.xml` settings/devices/plates migrate automatically on first launch.
  - **DPAPI Credential Protection**: Camera passwords are protected with Windows DPAPI (`CryptProtectData` / `CurrentUser` scope in `secrets.dat`) and redacted from logs and error text. Passwords are never written to XML, SQLite, Git, or release archives.
  - **Protected Inbound & Outbound API Integration (`ApiSecurityService`, `ApiGatewayProcessor`, `ExternalApiClientService`, `AccessCorrelationService`)**:
    - Inbound API protection with SHA-256 hashed API keys, DPAPI-encrypted HMAC-SHA256 request signing, 300s timestamp & SQLite replay-nonce protection, sliding-window rate limiting, IP allowlist, and role checks (`ReadOnly`, `AnprBridge`, `Integration`).
    - Outbound HTTPS-only external authorization sync (`X-API-Key`, `Bearer`, or signed `HMAC-SHA256`) with TLS pinning and credential redaction.
    - Opt-in loopback-only (`127.0.0.1`) HTTP listener (no firewall or external port changes) plus full correlation & violation management (`AccessRequests`, `Violations`, `Notifications`, `Reports`).
  - **Capability-Driven Hikvision ISAPI Client (XML + JSON)**:
    - Enforces HTTPS with Digest authentication and strict TLS certificate validation (with optional explicit per-camera SHA-256 certificate pinning).
    - Inspects `/ISAPI/System/deviceInfo` and capability endpoints (`/ISAPI/System/capabilities`, `/ISAPI/Traffic/capabilities`, `/ISAPI/ITC/capabilities`, `/ISAPI/Event/capabilities`).
    - Registered profiles:
      1. `deepinview-lpr-audit-v2`: *Hikvision ISAPI Traffic & Vehicle Detection Protocol v2.6* (`licensePlateAuditData/search` & single-record `licensePlateAuditData/record`).
      2. `itc-checkpoint-lplist-v2`: *Hikvision ISAPI ITC Entrance/Exit Checkpoint Protocol v2.x* (`searchLPList` & single-record `LPList/record`).
      3. `isapi-deviceinfo-only`: Safe fallback reporting exact unsupported reasons and required capability/manual data instead of guessing endpoints or overwriting full lists.
  - **Dedicated License Plate Sync (`PlateSyncService`)**: Paginated allowlist/blocklist inspection, green `AlreadyOnDevice` (0 writes), blocklist conflict detection (0 writes), single-record add + readback confirmation (`AddedAndVerified`), `UnconfirmedAfterWrite` read-first recovery after timeout, and double-click concurrency protection.
  - **Parking Flow & ANPR Ingestion (`ParkingFlowService`, `AnprStreamMonitor`)**: Consumes outbound HTTPS `/ISAPI/Event/notification/alertStream` without opening public ports or modifying Windows Firewall, resolves direction (`EntryOnly`, `ExitOnly`, `Bidirectional`, or `Uncertain` with 0 occupancy change), deduplicates duplicate/late events, and logs explicit connection outage intervals without fabricating missed passages.
  - **In-App Windows Updater (`UpdateService`, `GitHubAttestationVerifier`)**: Connected directly to `https://github.com/RoyalArm001/Smart-Vehicle-Access` (automatic startup + periodic background checks and `AutoDownloadAndUpdate` mode), compares numeric version components (`v1.10 > v1.9`), verifies SHA-256 against `SHA256SUMS.txt` and publisher authenticity via **GitHub Build Provenance Attestation** (Sigstore Fulcio X.509 chain + DSSE ECDSA signature + SLSA workflow provenance for `RoyalArm001/Smart-Vehicle-Access@refs/heads/main`), Windows Authenticode, or RSA-SHA256 signed manifests. Snapshots SQLite + settings + DPAPI secrets, asks operator confirmation before restarting, and rolls back automatically if startup or database migration fails.

## Physical Camera Verification Status

Automated xUnit tests verify all Hikvision ISAPI protocols, pagination, timeouts, blocklist conflicts, ANPR stream deduplication, uncertain direction handling, DPAPI protection, update rejection, and rollback using deterministic mock transports. Physical acceptance testing against live Hikvision hardware is pending on-site device availability.

## Authenticode / Release Manifest Signing Setup

The updater verifies SHA-256 checksums and requires publisher authenticity (`WinVerifyTrust` Authenticode OR `SHA256SUMS.txt.sig` signed with a trusted RSA key) before permitting one-click automatic installation:
1. Either sign `SmartVehicleAccess.exe` with an Authenticode code-signing certificate in `.github/workflows/release.yml` and set `_trustedPublisherSubjectSubstring`, **or** sign `SHA256SUMS.txt` into `SHA256SUMS.txt.sig` using an RSA private key in GitHub Secrets and embed its public PEM in `UpdateService`.
2. Until signing credentials are configured, verified-SHA releases can still be opened and downloaded manually from the official GitHub Releases page.

## Open in Visual Studio

Open [SmartVehicleAccess.sln](SmartVehicleAccess.sln) on Windows x64 with Visual Studio (.NET 10, **.NET desktop development**, **Desktop development with C++**, and **Python development** workloads).

| Project | Purpose |
| --- | --- |
| [SmartVehicleAccess.Core](src/Core) | C# backend services: SQLite storage, DPAPI credentials, Hikvision ISAPI profiles, plate sync, ANPR flow, and verified updater |
| [SmartVehicleAccess](src/Desktop) | C# WPF desktop application, Lucide vector artwork, dark/light themes, RU/EN/HY UI |
| [SmartVehicleAccess.Tests](tests/SmartVehicleAccess.Tests) | xUnit automated acceptance suite covering ISAPI sync, ANPR deduplication, DPAPI security, and update rollback |
| [PlateKey](src/Native) | Standalone C++17 CLI utility for ASCII plate key normalization |
| [Quality](tools/Quality) | Python standard-library checks for SVG assets, project XML, prompt history, and optional native CLI tests |
| [prompts](prompts) | Numbered user requirements and compliance tracking |

### Command line

```powershell
dotnet test tests/SmartVehicleAccess.Tests/SmartVehicleAccess.Tests.csproj -c Release -p:Platform=x64
dotnet build src/Desktop/SmartVehicleAccess.csproj -c Release -p:Platform=x64
dotnet src/Desktop/bin/x64/Release/net10.0-windows/SmartVehicleAccess.dll --check
python tools/Quality/check.py
./release.ps1 -NoZip
```

© 2026 Smart Vehicle Access. All rights reserved.
