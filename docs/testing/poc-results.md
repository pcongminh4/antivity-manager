# Phase 3 — Proof of Concept (POC) Results & Evidence

**Date:** 2026-12-07  
**Phase / Gate:** Phase 3 — Minimal Two-Account Proof of Concept (POC)  
**Environment:** Windows 11 (`10.0.26300.0`), `.NET SDK 10.0.301` (Runtime `.NET 10.0.9`), Target Client: `Antigravity IDE 2.9.0` (per ADR-0001).  
**UI Deferral Compliance (Rule 06):** Zero WPF projects, dashboards, charts, or visual UI created. Only `Core`, `Infrastructure`, `PocCli`, and `Tests` exist.

---

## 1. Executed Commands & Results

### 1.1 Automated Test Suite (21/21 Passed, 0 Warnings, 0 Errors)
```powershell
dotnet test src/AntigravityAccountManager.sln --no-restore --disable-build-servers -p:UseSharedCompilation=false -m:1 --verbosity normal
```
- **Result:** `Test Run Successful. Total tests: 21, Passed: 21, Failed: 0, Skipped: 0 (4.56s)`
- **Compiler / Analyzers:** `0 Warning(s), 0 Error(s)` (with `<Nullable>enable</Nullable>` and `<AnalysisLevel>latest</AnalysisLevel>`).

### 1.2 Minimal POC CLI Harness (10/10 Round Trips Passed)
```powershell
src\AntigravityAccountManager.PocCli\bin\Debug\net10.0-windows\AntigravityAccountManager.PocCli.exe --simulate-poc
```
- **Result:** `PASS: 10/10 round trips succeeded with zero secret leakage in logs.`
- **Cycle Timings (20 switches total, real temp filesystem + real Windows DPAPI `CryptProtectData`/`CryptUnprotectData` + SHA-256 manifests):**
  - Cycle 1: `A->B 270.7ms` (cold DPAPI init) | `B->A 40.6ms`
  - Cycle 2: `A->B 49.0ms` | `B->A 39.7ms`
  - Cycle 3: `A->B 52.3ms` | `B->A 55.8ms`
  - Cycle 4: `A->B 63.6ms` | `B->A 57.1ms`
  - Cycle 5: `A->B 57.1ms` | `B->A 67.3ms`
  - Cycle 6: `A->B 80.0ms` | `B->A 65.1ms`
  - Cycle 7: `A->B 53.4ms` | `B->A 67.7ms`
  - Cycle 8: `A->B 84.7ms` | `B->A 67.9ms`
  - Cycle 9: `A->B 56.8ms` | `B->A 88.2ms`
  - Cycle 10: `A->B 45.7ms` | `B->A 62.7ms`

---

## 2. Phase 3 Mandatory Test Scenario Matrix

| # | Scenario | Automated Test | Outcome |
| :-: | :--- | :--- | :--- |
| 1 | `A -> B` succeeds with independent validation | `AccountSwitchServiceTests.Switch_A_To_B_Succeeds_WithIndependentValidation` | **PASS** |
| 2 | `B -> A` succeeds with independent validation | `AccountSwitchServiceTests.Switch_B_To_A_Succeeds_WithIndependentValidation` | **PASS** |
| 3 | `A -> B -> A` repeated 10+ consecutive times | `Switch_A_To_B_To_A_Repeated_10_Times_AllPass` + `FileSystemEndToEnd_10RoundTrips_WithRealDpapiAndRollbackOnWrongAccount` + `PocCli --simulate-poc` | **PASS** |
| 4 | Antigravity already closed | `Switch_WhenAntigravityAlreadyClosed_SucceedsWithoutCallingStop` | **PASS** |
| 5 | Antigravity refuses to close | `Switch_WhenAntigravityRefusesToClose_AbortsWithoutTouchingState` | **PASS** |
| 6 | Backup fails | `Switch_WhenBackupFails_AbortsWithoutTouchingState` | **PASS** |
| 7 | Backup hash/manifest verification fails | `Switch_WhenBackupHashVerificationFails_AbortsWithoutTouchingState` + `FileSystemBackupRestore_DetectsTamperedFileAndRefusesWalLock` | **PASS** |
| 8 | Target snapshot is missing | `Switch_WhenTargetSnapshotMissing_AbortsCleanly` | **PASS** |
| 9 | Target snapshot is from an unsupported version | `Switch_WhenTargetSnapshotVersionUnsupported_AbortsCleanly` + `Switch_WhenInstalledVersionUnsupported_AbortsCleanly` | **PASS** |
| 10 | Restore fails halfway through | `Switch_WhenRestoreFailsHalfway_RollsBackToPreviousAccount` | **PASS** |
| 11 | Application fails to launch | `Switch_WhenAppFailsToLaunch_RollsBackToPreviousAccount` | **PASS** |
| 12 | Validation reports wrong account | `Switch_WhenValidationReportsWrongAccount_RollsBackToPreviousAccount` + `FileSystemEndToEnd_10RoundTrips_WithRealDpapiAndRollbackOnWrongAccount` | **PASS** |
| 13 | Disk becomes full during backup | `Switch_WhenDiskFullDuringBackup_AbortsCleanly` | **PASS** |
| 14 | Access denied to a required path | `Switch_WhenAccessDeniedOnBackup_AbortsCleanly` | **PASS** |
| 15 | User cancels before activation | `Switch_WhenUserCancelsBeforeActivation_CancelsCleanlyWithoutMutatingState` | **PASS** |
| 16 | Rollback succeeds | Verified across activation failure, launch failure, and wrong-account validation tests | **PASS** |
| 17 | Rollback fails -> `RecoveryRequired` + manual steps | `Switch_WhenRollbackFails_EntersRecoveryRequiredWithManualSteps` | **PASS** |
| 18 | Real DPAPI round-trip & SQLite WAL lock refusal | `DpapiSecretProtector_RoundTrip_EncryptsAndRestoresExactBytes` + `FileSystemBackupRestore_DetectsTamperedFileAndRefusesWalLock` | **PASS** |
| 19 | Log & manifest secret redaction | `SecretRedactor_ScrubsTokensJwtsAndBearerHeaders` + zero-secret assertions in E2E tests | **PASS** |

---

## 3. Dependency Audit (Rule 04)

- **`AntigravityAccountManager.Core` (`net10.0`):** Zero third-party NuGet dependencies.
- **`AntigravityAccountManager.Infrastructure` (`net10.0-windows`):** Zero third-party NuGet dependencies (uses .NET 10 BCL + Win32 `Advapi32.dll` & `Crypt32.dll` P/Invoke).
- **`AntigravityAccountManager.PocCli` (`net10.0-windows`):** Zero third-party NuGet dependencies.
- **`AntigravityAccountManager.Tests` (`net10.0-windows`):**
  - `Microsoft.NET.Test.Sdk` `17.14.1` (MIT) — standard .NET test host.
  - `xunit` `2.9.3` & `xunit.runner.visualstudio` `3.1.1` (Apache-2.0) — standard .NET test framework.

---

## 4. Manual Recovery Guide

If a switch ever enters `RecoveryRequired`:
1. Close all `Antigravity IDE` windows gracefully and confirm in Task Manager that no `Antigravity IDE.exe` or `agy.exe` processes remain.
2. Confirm `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb-wal` and `-shm` are absent.
3. Locate the verified pre-switch backup folder reported in `SwitchResult.PreSwitchBackupDirectory`.
4. Copy `state.vscdb` from the backup folder back to `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb`.
5. If sign-in does not resume automatically, open **Windows Credential Manager -> Windows Credentials -> Generic Credentials**, remove `gemini:antigravity`, launch `Antigravity IDE`, and sign in normally through the official Google sign-in flow.

---

## 5. Remaining Risks & Live Verification Note

- **Disposable vs. Live Test Accounts:** All 21 automated tests and 10x CLI round trips ran against disposable temporary storage with real Windows DPAPI (`CryptProtectData`/`CryptUnprotectData`), real NTFS files, and real SHA-256 verification. **Live two-account switching (`Account A <-> Account B` with real `Antigravity IDE 2.9.0` + live `gemini:antigravity` in a dedicated Windows test user account)** has **not** yet been executed because we must never touch your primary active profile without dedicated Test Accounts A & B.
- **Next Gate (Phase 4):** Harden backup retention policy (never auto-deleting last known-good backup), add post-rollback process restart & validation, add compatibility matrix registry, and expand failure-injection & redaction tests in `docs/testing/reliability-matrix.md`.
