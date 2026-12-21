# Full Application Completion & Direct Unpacked Release (`v1.11`)

## Prompt

«Ամբողջ ծրագիրը ամբողջությամբ թարմացրու և վերջնական փաթեթը պատրաստիր առանց ZIP-ի։»

## Summary of Changes

1. Completed remaining UI & backend modules (`Users` / `Roles & Permissions` with SQLite migration v3 `operators` table and last-admin protection) — all desktop sidebar modules are now active without placeholders.
2. Upgraded Doors & Barriers (`CommandStatus` vs `PhysicalStatus` separation, `door_events` table, local diagnostic/simulation event actions), Live Monitoring (active access session lifecycle + remaining window), Access Requests (manual request form + UTF-8 BOM CSV exports), API Integration (direction & error logs filtering + HMAC reference), and SQLite Backup & Restore (integrity check + pre-restore safety snapshot + folder access).
3. Added direct un-archived `SmartVehicleAccess.exe` distribution and GitHub attestation verification alongside `-NoZip` local unpacked packaging in `release.ps1`.
