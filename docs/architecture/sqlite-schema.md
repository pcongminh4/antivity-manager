# SQLite Metadata Schema & Migration Design

**Storage Scope:** Local non-secret application metadata only (`%LOCALAPPDATA%\AntigravityAccountManager\metadata.db`).  
**Strict Security Boundary (Rule 02 & Rule 04):** No passwords, access tokens, refresh tokens, cookies, authorization headers, or raw credential blobs are ever stored in SQLite. Profile snapshots and DPAPI-encrypted credentials live outside SQLite in ACL-restricted directories.

## NuGet Dependency Justification
- **`Microsoft.Data.Sqlite` `10.0.0`** (MIT License, Microsoft official): Minimal, high-reliability ADO.NET provider for SQLite with native parameterized queries and zero ORM overhead.

## Pragmas & Durability
Every connection executes:
```sql
PRAGMA foreign_keys = ON;
PRAGMA journal_mode = WAL;
PRAGMA synchronous = FULL;
```

## Entity-Relationship Diagram

```mermaid
erDiagram
    accounts ||--o{ profiles : owns
    accounts {
        TEXT id PK
        TEXT display_name
        TEXT expected_account_id
        INTEGER is_active
        TEXT created_utc
        TEXT updated_utc
        TEXT note
        TEXT cooldown_until_utc
    }
    profiles {
        TEXT id PK
        TEXT account_id FK
        TEXT client_name
        TEXT antigravity_version
        TEXT snapshot_directory
        TEXT manifest_sha256
        TEXT created_utc
    }
    backups {
        TEXT id PK
        TEXT profile_id
        TEXT backup_directory
        TEXT manifest_sha256
        TEXT client_name
        TEXT antigravity_version
        TEXT created_utc
        TEXT status
        INTEGER is_last_known_good
    }
    switch_operations {
        TEXT id PK
        TEXT source_profile_id
        TEXT target_profile_id
        TEXT started_utc
        TEXT ended_utc
        TEXT final_state
        TEXT failure_category
        TEXT summary
        TEXT backup_id
    }
    app_settings {
        TEXT key PK
        TEXT value
        TEXT updated_utc
    }
    schema_migrations {
        INTEGER version PK
        TEXT applied_utc
        TEXT description
    }
```

## Migration Strategy
- Forward-only integer schema versions tracked in `schema_migrations`.
- Each migration executes inside an explicit SQLite transaction (`Commit` on success, `Rollback` on error).
- Startup `InitializeAsync()` is idempotent and paired with `CheckIntegrityAsync()` (`PRAGMA quick_check;`).
