# Phase 4 — Reliability & Compatibility Matrix

**Date:** 2026-12-07  
**Phase / Gate:** Phase 4 — Reliability and Compatibility Hardening (**Gate Ready**)  
**Environment:** Windows 11 (`10.0.26300.0`), `.NET SDK 10.0.301` (Runtime `.NET 10.0.9`)  
**Command Executed:**
```powershell
dotnet test src/AntigravityAccountManager.sln --no-restore --disable-build-servers -p:UseSharedCompilation=false -m:1 --verbosity normal
```
**Result:** **27/27 Passed, 0 Failed, 0 Skipped, 0 Warnings, 0 Errors** (`3.36s`).  
**UI Deferral Compliance (Rule 06):** Zero WPF projects or UI screens created prior to Phase 4 gate approval.

---

## 1. Critical Safety & Failure-Injection Matrix

| Category | Scenario / Failure Mode | Test Coverage | Expected Behavior | Status |
| :--- | :--- | :--- | :--- | :--- |
| **Normal Switching** | `A -> B`, `B -> A`, 10x consecutive round trips (unit + real disk/DPAPI) | `AccountSwitchServiceTests` + `BackupRestoreAndSecurityTests` | Every switch creates verified backup, stages, activates, launches, and independently validates target | **PASS** |
| **Process Control** | Already closed vs. running & stops cleanly vs. refuses to close | `Switch_WhenAntigravityAlreadyClosed...`, `Switch_WhenAntigravityRefusesToClose...` | Aborts cleanly without touching disk/credentials if process refuses graceful close | **PASS** |
| **SQLite Safety** | Uncheckpointed `-wal`/`-shm` files present | `FileSystemBackupRestore_DetectsTamperedFileAndRefusesWalLock` | Refuses backup/restore until WAL files clear (prevents conversation corruption) | **PASS** |
| **Backup Integrity** | Backup write failure, disk full (`0x80070070`), access denied, SHA-256 tamper | `Switch_WhenBackupFails...`, `Switch_WhenDiskFull...`, `Switch_WhenAccessDenied...`, `FileSystemBackupRestore_DetectsTamperedFile...` | Aborts cleanly; active state untouched | **PASS** |
| **Backup Retention** | Bounded pruning (`MaxBackupsToKeep`) with oldest backup marked last known-good | `BackupRetention_PrunesOldBackups_ButNeverDeletesLastKnownGood` | Prunes excess old backups; **never** auto-deletes last known-good verified backup | **PASS** |
| **Backup Corruption** | Unreadable / malformed `manifest.json` in backup folder | `BackupRetention_SkipsCorruptedManifestWithoutSilentDelete` | Skips folder safely; never silently deletes without explicit confirmation | **PASS** |
| **Concurrency** | Overlapping concurrent `SwitchAsync` call | `AccountSwitch_ConcurrentSwitchIsRejectedDeterministically` | Second call rejected immediately (`SwitchAlreadyInProgress`) without corrupting active switch | **PASS** |
| **Compatibility Gate** | Supported `Antigravity IDE 2.9.0` vs. `2.5.0` (legacy), `2.10.0` (unknown), `Antigravity 2.36.0`, empty version | `CompatibilityRegistry_EnforcesStrictVersionGate`, `Switch_WhenInstalledVersionUnsupported...`, `Switch_WhenTargetSnapshotVersionUnsupported...` | Refuses switching on unknown or unsupported versions by default | **PASS** |
| **Cancellation** | User cancels (`CancellationToken`) after staging, before activation | `Switch_WhenUserCancelsBeforeActivation...` | Cleans up staging, returns `Cancelled`, active state untouched | **PASS** |
| **Rollback & Verification** | Mid-restore failure, launch failure, wrong-account validation; post-rollback re-validation | `Switch_WhenRestoreFailsHalfway...`, `Switch_WhenAppFailsToLaunch...`, `Switch_WhenValidationReportsWrongAccount...`, `AccountSwitch_RollbackValidatesPreviousAccount...` | Restores pre-switch backup, relaunches & validates previous account -> `RolledBack` | **PASS** |
| **Rollback Failure** | Rollback restore fails OR post-rollback validation fails | `Switch_WhenRollbackFails_EntersRecoveryRequiredWithManualSteps`, `AccountSwitch_RollbackValidatesPreviousAccount_AndEscalatesIfValidationFails` | Enters `RecoveryRequired` with non-developer manual steps + preserved backup ID/path | **PASS** |
| **Security & Redaction** | DPAPI `CurrentUser` encryption at rest + structured JSONL log redaction | `DpapiSecretProtector_RoundTrip...`, `SecretRedactor_ScrubsTokensJwtsAndBearerHeaders`, `RedactedFileLogger_WritesStructuredJsonlAndScrubsSecrets` | Credentials encrypted with Windows DPAPI; zero JWTs/Bearer/Google tokens/secrets in logs or manifests | **PASS** |

---

## 2. Version Compatibility Registry (Current)

| Client | Version | Classification | Storage Adapter | Notes |
| :--- | :--- | :--- | :--- | :--- |
| `Antigravity IDE` | `2.9.0` | **Supported** | `ide-v2.6+-dual-store` | Verified baseline (ADR-0001: `gemini:antigravity` + `state.vscdb`) |
| `Antigravity IDE` | `< 2.6.0` / unknown | **Unsupported / Unknown** | Blocked by default | Refused until regression-tested |
| `Antigravity` (Classic/2.0) | `2.36.0` | **Unknown (Deferred)** | Blocked by default | Deferred per ADR-0001 |

---

## 3. Non-Developer Manual Recovery Checklist

1. Close all **Antigravity IDE** windows cleanly (File -> Exit) and verify in Task Manager that no `Antigravity IDE.exe` or `agy.exe` processes remain.
2. Open `%APPDATA%\Antigravity IDE\User\globalStorage\` and verify `state.vscdb-wal` and `state.vscdb-shm` are no longer present.
3. Open the pre-switch backup folder shown in the error banner (`PreSwitchBackupDirectory`).
4. Copy `state.vscdb` from the backup folder into `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb`.
5. If sign-in is not restored automatically, open **Windows Credential Manager -> Windows Credentials -> Generic Credentials**, remove `gemini:antigravity`, relaunch **Antigravity IDE**, and sign in normally via Google.
