# Smart Vehicle Access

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
