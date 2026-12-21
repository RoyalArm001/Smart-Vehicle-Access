# Smart Vehicle Access

## [v1.13](https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.13)

- Added automatic SQLite database creation, corrupt-DB quarantine recovery, and schema/data self-healing (`VerifyAndRepairDatabase`, `DatabaseBootstrapReport`) across all 18 tables, missing columns, indexes, and baseline configuration/operator rows.
- Exposed live DB self-heal status and **Check & Repair Missing Parts** actions in Backup & Restore, System Info, startup notifications, and `--init-db` / `--repair-db` CLI flags.

## [v1.12](https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.12)

- Fixed `release.ps1` ordering so Visual Studio source packages (`SmartVehicleAccess-Source` / `SmartVehicleAccess-Source.zip`) exclude `bin/` and `obj/` build intermediates while preserving clean `-NoZip` unpacked local output.

## [v1.11](https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.11)

- Completed remaining management modules (`Users` / `Roles & Permissions` with SQLite migration v3 `operators` table and last-admin protection) — zero placeholder pages left in the desktop client.
- Upgraded Doors & Barriers (`CommandStatus` vs `PhysicalStatus` separation + `door_events` audit log + local simulation/diagnostic feedback buttons), Live Monitoring (active access session countdown lifecycle), Access Requests (manual request form + UTF-8 BOM CSV export), API Integration (direction & error filtering + HMAC header reference), and SQLite Backup & Restore (integrity check + pre-restore safety snapshot + folder shortcut).
- Added direct un-archived `SmartVehicleAccess.exe` release & updater verification support (with Sigstore provenance attestation) alongside `-NoZip` local unpacked packaging mode in `release.ps1`.

## [v1.10](https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.10)

- Completed full API backend & security layer (`ApiSecurityService`, `ApiGatewayProcessor`, `LoopbackApiServer`, `ExternalApiClientService`, `AccessCorrelationService`) with SQLite schema migration v2 (`api_clients`, `api_nonces`, `api_request_logs`, `outbound_api_configs`, `access_requests`, `violations`).
- Implemented SHA-256 hashed API keys, DPAPI-encrypted HMAC-SHA256 secrets, replay nonce & 300s timestamp window protection, sliding-window rate limiting, IP allowlist, and role enforcement.
- Completed WPF views for API Integration (outbound HTTPS client, API client generator, opt-in `127.0.0.1` loopback listener, local API tester, request/error logs), Access Requests, Violations (review dialog + CSV export), Notifications, and Reports.
- Added dual XML + JSON parsing to Hikvision ISAPI plate list search, status checks, and `alertStream` event ingestion, plus automatic correlation against active access requests.

## [v1.9](https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.9)

- Extended release ZIP download timeout to 10 minutes (with 15s metadata check timeout) and added automatic confirmation prompt when a verified GitHub update completes downloading in background.

## [v1.8](https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.8)

- Connected Windows desktop client directly to GitHub Releases (`RoyalArm001/Smart-Vehicle-Access`) for automatic startup and periodic remote update checks and downloads.
- Added Sigstore / GitHub Build Provenance Attestation (`actions/attest-build-provenance@v4` + `GitHubAttestationVerifier`) so Windows releases pushed to `main` are cryptographically verified against Fulcio Root CAs, DSSE signatures, and repository/branch provenance (`https://github.com/RoyalArm001/Smart-Vehicle-Access @ refs/heads/main`) without needing external signing secrets.
- Added configurable `AutoUpdateMode` (`ManualOnly`, `CheckAndNotify`, `AutoDownloadAndUpdate`) and check interval in SQLite settings plus live top-bar update notifications.

## [v1.7](https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.7)

- Added `SmartVehicleAccess.Core` service architecture separating Hikvision ISAPI, SQLite persistence (`winsqlite3`), DPAPI secrets, ANPR flow ingestion, and Windows self-update logic from WPF UI views.
- Implemented capability-driven Hikvision ISAPI device inspection (`deviceInfo`, `Traffic/capabilities`, `ITC/capabilities`, `Event/capabilities`), strict HTTPS certificate validation with optional explicit SHA-256 pinning, and DPAPI-encrypted camera credentials.
- Completed dedicated License Plate window with paginated camera allowlist/blocklist inspection, conflict prevention, single-record adds with readback verification, timeout recovery (`UnconfirmedAfterWrite`), and rapid double-click guards.
- Added outbound HTTPS `alertStream` ANPR ingestion, `Entry`/`Exit`/`Uncertain` direction resolution, SQLite passage history with filters & CSV export, duplicate/late event protection, and connection outage tracking.
- Implemented in-app GitHub Releases updater pinned to `RoyalArm001/Smart-Vehicle-Access` with numeric version comparison (`v1.10 > v1.9`), SHA-256 + Authenticode/RSA manifest verification, progress reporting, operator confirmation, data snapshots, and automatic rollback on failure.
- Added xUnit acceptance test suite (`tests/SmartVehicleAccess.Tests`) and integrated `dotnet test` into CI.

## [v1.5](https://github.com/RoyalArm001/Smart-Vehicle-Access/releases/tag/v1.5)

- Separate Windows x64 and Visual Studio source packages with SHA-256 checksums.
- Automatic tags and releases for successful builds on main.
- Project overview and links to requirements and version history.

## [v1.4](https://github.com/RoyalArm001/Smart-Vehicle-Access/tree/v1.4)

- Visual Studio solution with native C# WPF client, C++ plate utility and Python quality checks.
- Local device inventory, settings, themes and three navigation languages.
