---
name: sqlite-data-management
description: >-
  Use this skill when designing, creating, migrating, or testing local SQLite metadata storage
  for accounts, profiles, backup manifests, switch history, and non-secret app settings.
---

# SQLite Data Management

Manage local SQLite persistence strictly for non-secret application metadata with versioned migrations and recovery testing.

## Strict Data Boundary

- **Allowed in SQLite:** Account labels, local IDs, profile identifiers/paths, compatibility metadata, backup manifests/hashes, switch operation history, schema migrations, and non-secret app settings.
- **Forbidden in SQLite:** Passwords, access tokens, refresh tokens, cookies, authorization headers, or raw credential blobs. Keep profile snapshots outside SQLite and protect them separately.

## Procedure

1. **Define explicit schema and migrations:** Create forward-only, versioned SQL migration scripts tracked in a `schema_migrations` table. Suggested core tables:
   - `accounts`: local ID, display name, created/updated timestamps, active marker
   - `profiles`: account ID, profile location/identifier, compatibility metadata, created timestamp
   - `backups`: profile ID, backup location, manifest hash, Antigravity version, created timestamp, status
   - `switch_operations`: source profile, target profile, start/end timestamps, outcome, failure category, rollback outcome
   - `app_settings`: non-secret key/value settings only
2. **Configure SQLite safely:** Enable foreign keys (`PRAGMA foreign_keys = ON;`) and appropriate durability/journal settings (e.g., WAL mode where suitable for single-user desktop access).
3. **Use transactions and parameterized SQL:** Wrap related metadata updates in explicit transactions. Parameterize every SQL query; never interpolate user input into SQL strings.
4. **Define retention and cleanup rules:** Align backup metadata cleanup with the filesystem backup retention policy, ensuring the last known-good backup record is never auto-deleted.
5. **Document the schema:** Maintain an up-to-date schema diagram and migration notes in `docs/architecture/`.
6. **Test database lifecycle:** Write automated tests covering fresh database creation, sequential migrations, idempotent startup, foreign-key enforcement, corruption detection, and recovery behavior.

## Verification

- Confirm all SQL statements use parameters and zero secret fields exist in the schema.
- Confirm migration and corruption-recovery tests pass via `dotnet test`.
