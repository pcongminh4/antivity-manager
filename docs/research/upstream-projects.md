# Phase 1 — Upstream Project Research Report

**Date:** 2026-12-03  
**Phase / Gate:** Phase 1 — Repository and Upstream Research (evidence-based implementation hypothesis; no switching code implemented)  
**Compliance:** Rule 03 (`03-research-and-evidence.md`), `upstream-project-research` skill. No upstream code has been copied.

---

## 1. Executive Summary

Four candidate community Antigravity account switchers were resolved and inspected directly at the source-code level, while one named candidate (`binhake/antigravity-account-switcher`) was verified to return **HTTP 404** (absent, renamed, or private).

The source inspection uncovered **three critical architectural findings** that directly shape Phase 2 (Local Storage Investigation) and our Windows WPF design:

1. **Version-dependent Windows storage split (SQLite vs. Windows Credential Manager):**
   - Older Antigravity / Antigravity IDE (`< 2.6.0`) stores session state primarily in `%APPDATA%\Antigravity\User\globalStorage\state.vscdb` (or `Antigravity IDE\User\globalStorage\state.vscdb`) under `ItemTable` keys (`antigravityUnifiedStateSync.oauthToken`, `antigravityUnifiedStateSync.userStatus`, `antigravityAuthStatus`, etc.).
   - Newer Antigravity IDE (`>= 2.6.0`) and `agy` CLI on Windows additionally store credentials in **Windows Credential Manager** under generic target `gemini:antigravity` (`Advapi32.dll` `CredReadW` / `CredWriteW` / `CredDeleteW`) plus a standalone token file (`ideStandaloneToken`), while still synchronizing `state.vscdb`.
2. **Graceful shutdown + SQLite WAL checkpointing is mandatory:**
   - Force-killing Antigravity (`Stop-Process -Force` / `taskkill /F`) caused documented conversation history loss and SQLite WAL corruption (`BoyGR/antigravity-account-switcher#7`). Graceful shutdown (`WM_CLOSE` / app quit) and waiting for `-wal` / `-shm` cleanup before touching `state.vscdb` is essential.
3. **Avoid custom OAuth token minting / third-party login flows:**
   - Community users reported Google Antigravity account ToS suspensions when signing in through an extension's own OAuth flow (`BoyGR/antigravity-account-switcher#10`). Our tool should **never** implement custom Google OAuth login or token minting; it must only snapshot and restore state created by the user's own official Antigravity sign-in.

---

## 2. Repository & License Table

| Candidate in Plan | Verified Repository | Status | License | Code Reuse Policy | Branch | Inspected Commit SHA | Last Pushed (UTC) | Stars / Open Issues |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `binhake/antigravity-account-switcher` | `https://github.com/binhake/antigravity-account-switcher` | **Not Found (404)** (`binhake` has no matching public repo) | N/A | N/A | N/A | N/A | N/A | N/A |
| `Draculabo/AntigravityManager` | `https://github.com/Draculabo/AntigravityManager` | **Verified** | **CC BY-NC-SA 4.0** (GitHub API reports `NOASSERTION`; verified in `LICENSE`) | **Do NOT copy code** (NonCommercial + ShareAlike; clean-room behavioral reference only) | `main` | `c857c6560d6ed7fd6000f6c3d743d620b7b07052` | 2026-12-02 | 2,637 / 17 |
| `AntigravityAccManager` | `https://github.com/Ron-Niri/AntigravityAccManager` | **Verified** | **Apache-2.0** | Permissive (with notice/attribution); clean-room preferred due to in-IDE extension architecture | `main` | `381ffb8b7a708f131ca10be06bcbe6da6af4163c` | 2026-09-26 | 4 / 0 |
| `Antigravity Account Switcher Extension` (Candidate A) | `https://github.com/BoyGR/antigravity-account-switcher` | **Verified** | **MIT** (GitHub API reports `NOASSERTION`; verified in `LICENSE`) | Permissive (with copyright/license notice) | `main` | `652d1cd327019004290dbca6bd8607b1cb54b56a` | 2026-11-26 | 13 / 1 |
| `Antigravity Account Switcher Extension` (Candidate B) | `https://github.com/Doomd/antigravity-account-switcher` | **Verified** | **MIT** | Permissive (with copyright/license notice) | `master` | `84d74e8c05f2edc1134a5b279286eb3944112eba` | 2026-01-11 | 11 / 0 |

*(Note: `lbjlaq/Antigravity-Manager` at `7cc1865821af056a09bd7ba654c1787297313406` was also observed during search as a large Tauri/Rust manager with 34.8k stars, but the four plan-aligned repositories above were prioritized for deep source inspection.)*

---

## 3. Relevant Source Files, Functions & Line Ranges

### 3.1 `Draculabo/AntigravityManager` (`c857c656`)
- `src/modules/antigravity-runtime/credentials/clientAccountWrite.ts`
  - `resolveClientAccountStorage()` (L50–84): Routes storage by client (`agy`, `ide`, `classic`) and version (`compareVersion(version.shortVersion, '2.6.0') >= 0` -> `'credential-store'`, else `'sqlite'`).
  - `prepareClientAccountWrite()` (L87–228): Preflights write permissions, prepares recovery backup (`prepareWindowsIdeRecovery`), writes SQLite (`writeSqlite`), and on Windows IDE `>= 2.6.0` writes both Windows Credential Manager (`writeVerifiedWindowsAntigravityCredential`) and standalone token file (`writeIdeStandaloneCredentialPayload`).
- `src/modules/antigravity-runtime/credentials/windowsCredentialStore.ts`
  - `readWindowsCredentialSnapshot()` (L45–105), `restoreWindowsCredentialSnapshot()` (L108–152), `readWindowsCredential()` (L155–212), `writeWindowsCredential()` (L214–247): Direct Win32 `Advapi32.dll` P/Invoke-equivalent (`CredReadW`, `CredWriteW`, `CredDeleteW`, `CredFree`) for `CRED_TYPE_GENERIC` (`type: 1`, `persist: 2` = `CRED_PERSIST_LOCAL_MACHINE`) with buffer zeroing and byte-exact readback verification.
- `src/modules/antigravity-runtime/credentials/windowsIdeRecovery.ts`
  - `prepareWindowsIdeRecovery()` (L49–85): Captures Windows Credential Manager target `gemini:antigravity` + standalone token file into `<dbPath>.account-switch.credentials.backup` after client exit.
  - `restoreWindowsIdeCredentials()` (L88–137): Verifies all IDE/Classic processes are closed before restoring credential snapshot and standalone file with readback check.
- `src/modules/antigravity-runtime/credentials/windowsAgyAccountWrite.ts`
  - `writeWindowsAgyAccount()` (L81–144): Atomic multi-target write (CLI token file, Google OAuth file, Windows Credential Manager) with pre-write snapshots, drift detection, and reverse-order rollback on failure.
- `src/modules/account/persistence/antigravity-state-database.ts`
  - `KEYS_TO_BACKUP` (L26–32), `readCurrentAccountInfoFromDbPath()` (L141–311), `backupAccount()` (L352–405), `restoreAccount()` (L408–424).
- `src/modules/antigravity-runtime/ideAccountIdentity.ts`
  - `readHubCsrfToken()` (L92–128): Reads `--csrf_token` or `~/.gemini/antigravity/daemon/hub_<port>.json` verifying exact PID and port.
  - `confirmIdeAccountIdentity()` (L147–253): Walks descendant `agy.exe --hub --app_data_dir antigravity` processes of the launched IDE PID and queries loopback Connect-RPC `/exa.language_server_pb.LanguageServerService/GetAuthStatus` and `GetUserStatus` to verify `hasValidAuth === true` and `email === expected`, then re-checks process tree stability.

### 3.2 `BoyGR/antigravity-account-switcher` (`652d1cd3`)
- `src/antigravity/account-switcher.ts`
  - `switchAntigravityAccount()` (L185–518): Orchestrates instant token swap (Antigravity IDE path via `IdeStateService.performIdeAccountSwitch`, or VS Code path via `TokenVaultService.applyCredential` + graceful `taskkill /PID /T` -> `/F` fallback).
  - `waitForAccountCondition()` (L53–103): Polls hub account status up to 45s.
- `src/antigravity/ide-state-service.ts`
  - `ProtobufUtils` (L33–164): Encodes `oauthTokenInfoSentinelKey` and `userStatusSentinelKey` unified state entries.
  - `getProductInfo()` (L182–252): Resolves `%APPDATA%\Antigravity IDE` (fallback `%APPDATA%\Antigravity`) and `User\globalStorage\state.vscdb`.
  - `captureCurrentIdeState()` (L280–329): Reads `antigravityUnifiedStateSync.oauthToken`, `antigravityUnifiedStateSync.userStatus`, `antigravity.profileUrl` from `state.vscdb`.
  - `getWorkerScriptContent()` (L375–554) & `performIdeAccountSwitch()` (L559–655): Spawns detached Node worker (`ELECTRON_RUN_AS_NODE=1`), calls `workbench.action.quit`, waits 12s for natural exit + 8s for `taskkill /PID` + 3s `/F`, waits for `-wal`/`-shm` checkpoint, writes `state.vscdb` via `.tmp` rename (after `.bak` copy), and relaunches IDE via `.relaunch-antigravity.bat`.

### 3.3 `Ron-Niri/AntigravityAccManager` (`381ffb8b`)
- `src/ide-state.cjs`
  - `loadCodec()` (L6–39): Extracts Protobuf `FileDescriptorProto` definitions from `<appRoot>/out/main.js` to encode/decode `UserStatus`.
  - `pushStatus()` (L63–67): Calls internal `api.pushUpdate({ topicName: 'uss-userStatus', appliedUpdate: { key: 'userStatusSentinelKey', ... } })`.
- `src/switch.cjs`
  - `capture()` (L14–19): Captures current `OAuthPreferences` token and `UserStatus`.
  - `applySession()` (L21–40): Sets token + pushes `UserStatus`, polls for synchronization, executes `antigravity.handleAuthRefresh` and `antigravity.restartLanguageServer`, then verifies both token and email.
  - `switchSession()` (L42–55): Saves rollback snapshot before applying and automatically restores previous session on failure.

### 3.4 `Doomd/antigravity-account-switcher` (`84d74e8c`)
- `scripts/profile_manager.ps1`
  - `Save-Profile` (L52–89): Deletes existing saved profile folder and recursively copies `%APPDATA%\Antigravity\User` into `%APPDATA%\Antigravity\Profiles\<Name>`.
  - `Switch-Profile` (L91–148): Force-kills `Antigravity` (`Stop-Process -Force`), renames `User` to `User_switching_backup`, copies saved profile into `User`, schedules a background job to delete the backup after 5 seconds, and relaunches via `explorer.exe`.

---

## 4. Sequence Diagrams

### 4.1 Multi-Store Transactional Switch with Verification & Rollback (Reference Pattern: `Draculabo/AntigravityManager`)

```mermaid
sequenceDiagram
    participant Mgr as Account Manager
    participant Proc as Antigravity IDE / agy.exe
    participant DB as state.vscdb (SQLite)
    participant Cred as Win Credential Manager (gemini:antigravity)
    participant Hub as Loopback LanguageServerService

    Mgr->>Mgr: Preflight (detect version, check writable paths, select store)
    Mgr->>Proc: Request graceful stop & wait for process tree exit
    Mgr->>Cred: CredReadW snapshot (pre-switch recovery)
    Mgr->>DB: Backup current state / keys
    Mgr->>DB: Write target ItemTable state (SQLite)
    alt Antigravity IDE >= 2.6.0 on Windows
        Mgr->>Cred: CredWriteW target payload + readback verify
        Mgr->>Mgr: Write standalone token file + readback verify
    end
    Mgr->>Proc: Launch Antigravity IDE (capture root PID)
    Mgr->>Hub: Discover descendant agy.exe --hub + hub_<port>.json
    Mgr->>Hub: POST GetAuthStatus & GetUserStatus (loopback)
    alt hasValidAuth == true AND email == expected
        Mgr-->>Mgr: Commit & report Verified Success
    else Launch, write, or identity check fails
        Mgr->>Proc: Stop Antigravity IDE
        Mgr->>Cred: Restore saved CredReadW snapshot + readback verify
        Mgr->>DB: Restore pre-switch DB backup
        Mgr-->>Mgr: Report Rollback Succeeded (or RecoveryRequired)
    end
```

### 4.2 Whole-Directory Copy Pattern (Reference Pattern: `Doomd/antigravity-account-switcher` — Anti-Pattern)

```mermaid
sequenceDiagram
    participant Script as profile_manager.ps1
    participant Proc as Antigravity.exe
    participant FS as %APPDATA%\Antigravity\User

    Script->>Proc: Stop-Process -Force (unsafe: risks WAL corruption)
    Script->>FS: Rename User -> User_switching_backup
    Script->>FS: Copy Profiles\<Name> -> User
    Script->>FS: Background job: Delete backup after 5s (no validation!)
    Script->>Proc: Start-Process explorer.exe Antigravity.exe
    Note over Script,Proc: No Credential Manager update, no post-start check, no rollback
```

---

## 5. Storage Components Handled by Each Project

| Storage Component | `Draculabo/AntigravityManager` | `BoyGR/antigravity-account-switcher` | `Ron-Niri/AntigravityAccManager` | `Doomd/antigravity-account-switcher` |
| :--- | :--- | :--- | :--- | :--- |
| `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb` (and legacy `Antigravity\`) | **Yes** — patches `ItemTable` keys (`oauthToken`, `userStatus`, `authStatus`, `agentManagerInitState`, `enterprisePreferences`) | **Yes** — patches `ItemTable` keys via detached `sql.js` worker (`oauthToken`, `userStatus`, `antigravityOnboarding`, `profileUrl`) | **Indirect** — mutates via internal IDE APIs (`OAuthPreferences` + `uss-userStatus`) | **Yes (whole `User\` copy)** — legacy `%APPDATA%\Antigravity\User` only |
| Windows Credential Manager (`gemini:antigravity`) | **Yes** — `Advapi32.dll` `CredReadW` / `CredWriteW` / `CredDeleteW` (for IDE `>= 2.6.0` and `agy` CLI) | **Yes** — via `TokenVaultService` | **No** | **No** |
| IDE Standalone Token File (`ideStandaloneToken`) | **Yes** — written & backed up alongside Credential Manager on IDE `>= 2.6.0` | **No** | **No** | **No** |
| `agy` CLI token / Google OAuth files | **Yes** (`agyCliTokenStore`, `googleOAuthCredentialStore`) | **No** | **No** | **No** |
| Process must be closed? | **Yes** (for IDE/Classic file & credential writes) | **Yes** (for IDE `state.vscdb` injection; restarts `agy` hub for VS Code) | **No** (hot-switches inside IDE extension host + restarts language server) | **Yes** (force-kills process) |
| Post-restart account validation | **Yes** — independent loopback RPC `GetAuthStatus` + `GetUserStatus` on freshly launched IDE's descendant `agy.exe --hub` | **Partial / Weak** — returns `verified: true` *before* detached IDE restart completes | **Yes** — reads back `OAuthPreferences` + `UserStatus` after language server restart | **No** |

---

## 6. Verified Facts vs. Hypotheses vs. Risks

| Item | Classification | Evidence / Source | Implication for Our Project |
| :--- | :--- | :--- | :--- |
| Antigravity IDE uses `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb` (and legacy `%APPDATA%\Antigravity\...`) with `ItemTable` keys `antigravityUnifiedStateSync.oauthToken` and `antigravityUnifiedStateSync.userStatus`. | **Verified in upstream code** (needs local Phase 2 confirmation on installed build) | `Draculabo/.../antigravity-state-database.ts:26-32`, `BoyGR/.../ide-state-service.ts:198-242,301-320` | Primary SQLite target to inventory in Phase 2. |
| Antigravity IDE `>= 2.6.0` on Windows uses Windows Credential Manager generic target `gemini:antigravity` + a standalone token file in addition to `state.vscdb`. | **Verified in upstream code** (needs local Phase 2 confirmation) | `Draculabo/.../clientAccountWrite.ts:60-65,191-196`, `windowsIdeRecovery.ts:16,64-77` | Restoring only `state.vscdb` or `User\` will fail on modern Antigravity IDE builds. Must verify in Phase 2! |
| Force-killing Antigravity causes SQLite WAL corruption and conversation history loss. | **Verified via real user issue & fix** | `BoyGR/antigravity-account-switcher#7`, `ide-state-service.ts:457-488` | Always shut down gracefully (`CloseMainWindow` / `WM_CLOSE`) and wait for `-wal`/`-shm` checkpoint; abort rather than corrupting state. |
| Custom OAuth login flows inside third-party switchers have been associated with Google account ToS disablement warnings. | **Verified user report** | `BoyGR/antigravity-account-switcher#10` | Never implement custom Google OAuth login or token minting. Only snapshot/restore existing user-authenticated local state. |
| Loopback `agy.exe --hub` discovery (`~/.gemini/antigravity/daemon/hub_<port>.json`) exposes `GetAuthStatus` and `GetUserStatus`. | **Verified in upstream code** (needs local Phase 2 confirmation) | `Draculabo/.../ideAccountIdentity.ts:92-210`, `BoyGR/.../pull/9` | Strong candidate for independent post-switch account validation in Phase 3 without relying on filenames or cached labels. |
| Copying entire `%APPDATA%\Antigravity\User` directory works cleanly across modern versions. | **Refuted / High Risk** | `Doomd/.../profile_manager.ps1` ignores `Antigravity IDE`, Credential Manager, and WAL locks; duplicates gigabytes of non-auth user data. | Do not blindly copy/overwrite the entire `User` folder without proving exact minimal state scope in Phase 2. |

---

## 7. Known Bugs & Compatibility Risks Observed

1. **Conversation history loss / SQLite corruption (`BoyGR#7`):** Force-killing the Electron/IDE process leaves SQLite `-wal` / `-shm` uncheckpointed; overwriting `state.vscdb` immediately corrupts workspace/conversation state.
2. **ToS / Account suspension risk (`BoyGR#10`):** Third-party tools running custom OAuth client flows or refreshing tokens directly outside official Antigravity binaries carry ToS risk.
3. **Antigravity version drift (`Draculabo` 2.6.0 split & `BoyGR#9`):** Antigravity migrated from SQLite-only storage to Windows Credential Manager (`gemini:antigravity`) + standalone token file in `>= 2.6.0`, and moved hub CSRF tokens from CLI flags to `~/.gemini/antigravity/daemon/hub_<port>.json` in CLI `1.5.2+`.
4. **Plaintext secret leakage on disk (`BoyGR`):** Writing `.inject-payload.json` containing OAuth tokens to disk in plaintext violates our Rule 02; any temporary staging or backups in our app must be ACL-restricted and DPAPI-protected where appropriate.
5. **Premature backup deletion (`Doomd`):** Deleting pre-switch backups on a blind 5-second timer destroys recovery points if the new profile fails to authenticate.

---

## 8. Approaches Worth Adopting vs. Approaches to Avoid

### Worth Adopting (Clean-Room Design in C# / .NET)
- **Version-aware storage adapters:** Detect exact installed Antigravity version before switching and dispatch to a version-verified adapter (refusing unknown versions by default).
- **Graceful shutdown + WAL checkpoint wait:** Request graceful close, wait for full process tree exit (including `agy.exe` descendants), and confirm `-wal` / `-shm` files are absent before modifying `state.vscdb`.
- **Win32 Credential Manager snapshot/restore via C# P/Invoke (`Advapi32.dll`):** Capture exact `CREDENTIALW` metadata + blob before switching, verify writes via readback, and restore exact snapshot (or delete if previously absent) on rollback — **only after** Phase 2 confirms whether our target Antigravity build uses `gemini:antigravity` and with explicit human approval.
- **Independent post-start validation:** Verify the active account after launch using the launched process tree's local `agy.exe --hub` (`GetAuthStatus` + `GetUserStatus`) or verified non-secret runtime signal — never assume success from file copy or process launch alone.
- **Strict pre-switch recovery point:** Persist a verified pre-switch backup (with manifest hashes) and keep it until post-start validation succeeds.

### Approaches to Avoid
- **Copying code from `Draculabo/AntigravityManager`:** Prohibited by its CC BY-NC-SA 4.0 license; use clean-room C# design informed only by observed concepts.
- **Custom Google OAuth login or token refreshing:** Violates Rule 02 and risks user account disablement (`BoyGR#10`).
- **Force-killing Antigravity by default:** Causes SQLite WAL and conversation corruption (`BoyGR#7`).
- **Blind whole-`User` folder replacement (`Doomd`):** Bloated, misses Credential Manager, and risks losing unrelated editor settings/extensions/conversations.
- **In-IDE `out/main.js` protobuf scraping (`Ron-Niri`):** Extremely brittle across Antigravity updates and incompatible with a standalone WPF desktop manager.

---

## 9. Recommended Implementation Strategy (Hypothesis for Phase 2)

1. **Phase 2 first:** Do not hardcode any paths or Credential Manager targets yet. Run controlled E1–E8 experiments on the local Windows environment (with a dedicated test setup) to confirm:
   - Which Antigravity product(s) and exact version(s) are installed (`Antigravity`, `Antigravity IDE`, `agy` CLI).
   - Whether `state.vscdb`, Windows Credential Manager (`gemini:antigravity`), `ideStandaloneToken`, and/or `~/.gemini/antigravity/` files change between Account A and Account B.
   - Whether any auth artifacts are DPAPI-protected or machine/user-bound.
   - Whether loopback `hub_<port>.json` + `GetAuthStatus`/`GetUserStatus` works on the installed version for non-secret post-switch validation.
2. **Snapshot-based, non-OAuth switching:** Capture opaque verified snapshots of the proven required state components (encrypted/DPAPI-protected at rest in an ACL-restricted directory) rather than parsing or minting OAuth tokens.

---

## 10. Unanswered Questions & Unknowns (To Resolve in Phase 2)

1. What exact Antigravity client (`Antigravity` vs. `Antigravity IDE` vs. `agy` CLI) and version is installed on the target Windows machine?
2. On the installed version, is authentication stored in `state.vscdb` only, Windows Credential Manager (`gemini:antigravity`) + standalone token file, or both?
3. What is the exact path of the standalone token file (`ideStandaloneToken`) on Windows, and is its content DPAPI-encrypted or bound to a machine/user ID (`serviceMachineId` / `storage.json`)?
4. Does restoring only the auth keys/credentials preserve conversation history cleanly, or do Antigravity conversations/workspaces also bind to account identity?
5. Does the installed Antigravity version expose `~/.gemini/antigravity/daemon/hub_<port>.json` and `GetAuthStatus`/`GetUserStatus` on loopback for independent validation?
6. Note on `binhake/antigravity-account-switcher`: The repository returned 404; if the user has a private URL or renamed slug for it, it can be inspected separately.
