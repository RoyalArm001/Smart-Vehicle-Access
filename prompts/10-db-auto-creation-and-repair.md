# Automatic Database Creation & Self-Healing (`v1.13`)

## Prompt

«Ծրագիրը պետք է ունենա բազայի ավտոմատ ստեղծման հնարավորություն և կարողանա լրացնել բացակայող մասերը։»

## Summary of Changes

1. Added `LocalRepository.SchemaRepair.cs` (`VerifyAndRepairDatabase()` + `DatabaseBootstrapReport`) which automatically creates `access.db` on clean machines and validates/repairs every expected table (`18` tables), missing column (`PRAGMA table_info` + `ALTER TABLE ADD COLUMN`), index, and baseline seed/default rows (`parking_state` recomputed from passages, `app_settings`, `outbound_api_configs`, active `Administrator` operator, and partial door/camera/plate fields).
2. Added safe corrupt-database quarantine in `SqliteDatabase` / `LocalRepository` so unreadable/corrupt DB files are moved to `backups/corrupt-*` and rebuilt automatically without crashing startup.
3. Exposed DB repair status and one-click **Check & Repair Missing Parts** controls in **Backup & Restore**, **System Info**, startup banners, and `--init-db` / `--repair-db` CLI flags.
4. Verified with xUnit tests covering clean auto-creation, dropped tables/columns/defaults repair, and corrupt-file recovery.
