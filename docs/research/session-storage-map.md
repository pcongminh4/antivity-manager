# Phase 2 — Local Storage and Session Investigation Map

**Date:** 2026-12-03  
**Phase / Gate:** Phase 2 — Local Storage and Session Investigation (**Read-Only Live Baseline Captured; Disposable E1–E8 A/B Diff Pending**)  
**Compliance:** Rule 02 (`02-security-and-privacy.md`), Rule 03 (`03-research-and-evidence.md`), `session-storage-investigation` skill. Zero secret values, tokens, or file contents have been read or recorded.

---

## 1. Verified Local Environment Baseline

Collected via non-invasive binary inspection and user-approved read-only zero-secret metadata scan (`Collect-StorageInventory.ps1 -Label LiveReadOnlyBaseline`, 4,631 files hashed, 1 matching Credential Manager target metadata entry):

| Property | Verified Value |
| :--- | :--- |
| **Operating System** | `Microsoft Windows NT 10.0.26300.0` (Windows 11) |
| **Selected .NET LTS SDK** | `.NET 10.0.301` (current LTS; `.NET 8.0.416` also installed) |
| **Primary Target Client (ADR-0001)** | `Antigravity IDE` — `%LOCALAPPDATA%\Programs\Antigravity IDE\Antigravity IDE.exe` (**Version `2.9.0`**) |
| **Secondary Installed Client (Deferred)** | `Antigravity` — `%LOCALAPPDATA%\Programs\Antigravity\Antigravity.exe` (**Version `2.36.0`**) |
| **Standalone `agy` CLI in PATH** | Not found in `PATH` (`where.exe agy` returned empty) |
| **Confirmed Storage Roots** | `%APPDATA%\Antigravity IDE` (1,352 files), `%APPDATA%\Antigravity` (138 files), `%USERPROFILE%\.gemini\antigravity` (3,141 files). `%LOCALAPPDATA%\Antigravity IDE` and `%USERPROFILE%\.antigravity` do **not** exist. |
| **Confirmed Credential Manager Target** | `gemini:antigravity` (`Type=1` Generic, `Persist=2` LocalMachine, `BlobSize=621` bytes, `HasUserName=True`, `LastWrittenUtc=2026-11-07T16:06:50Z`) |
| **Confirmed SQLite State DB** | `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb` (`1,216,512` bytes, clean — no `-wal`/`-shm` while closed) |
| **Confirmed Hub Discovery Files** | `%USERPROFILE%\.gemini\antigravity\daemon\hub_<port>.json` (~140 bytes each) |
| **Decision Record** | [ADR-0001](file:///c:/github-projects/antivity-manager/docs/decisions/0001-target-client-and-storage-scope.md) |

---

## 2. Safety & Disposable Test Environment Setup

Do **not** execute E1–E8 against your primary Windows user account's only active Antigravity profile.

1. **Create a dedicated local Windows test user** (e.g., `agy-test`) or use a disposable Windows Sandbox / VM.
2. **Use two developer-controlled Google test accounts** labeled strictly by aliases **`A`** and **`B`** (never record real passwords or tokens).
3. **Close unrelated applications** during capture so file diffs stay clean.
4. **Create a manual recovery copy** before any experiment (see Section 5).
5. **Run only zero-secret metadata collection** using [Collect-StorageInventory.ps1](file:///c:/github-projects/antivity-manager/docs/research/Collect-StorageInventory.ps1), which hashes files and lists Windows Credential Manager target names/sizes **without ever reading or printing credential blobs or file contents**.

---

## 3. Disposable Investigation Protocol (E1–E8)

Run each step inside the dedicated Windows test user account (`agy-test`), closing Antigravity gracefully before capturing each snapshot so SQLite WAL files (`-wal`/`-shm`) checkpoint cleanly:

| Experiment | Pre-Condition | Action | Command / Capture | Question Answered | Status |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **E1** | Signed out (fresh test user) | Launch target Antigravity client once, wait for idle, close gracefully | `.\Collect-StorageInventory.ps1 -Label E1` | What baseline files and credentials are created at first launch? | Pending |
| **E2** | E1 baseline | Launch client, sign in as **Account A**, wait for ready, close gracefully | `.\Collect-StorageInventory.ps1 -Label E2` + diff `E1 -> E2` | Which files and Credential Manager entries are created/modified on sign-in? | Pending |
| **E3** | Account A signed in | Re-launch client (verify A remains signed in), close gracefully | `.\Collect-StorageInventory.ps1 -Label E3` + diff `E2 -> E3` | Which state persists vs. churns across a normal restart? | Pending |
| **Snapshot A** | E3 verified | Copy candidate state bundle (files + export/record Credential Manager presence) to `C:\temp\agy-phase2\snapshot-A` | Manual/scripted isolated copy | Preserve clean baseline of Account A before sign-out | Pending |
| **E4** | Account A signed in | Launch client, sign out normally, close gracefully | `.\Collect-StorageInventory.ps1 -Label E4` + diff `E3 -> E4` | Which files/keys/credentials are cleared vs. retained on sign-out? | Pending |
| **E5** | Clean signed-out state | Sign in as **Account B**, wait for ready, close gracefully; preserve `snapshot-B` | `.\Collect-StorageInventory.ps1 -Label E5` + diff `E3 -> E5` | Which components differ between Account A and Account B? | Pending |
| **E6** | B active; A/B snapshots saved | Restore **Snapshot A** while app is closed, launch client, independently check active account | Verify active account == `A` (UI + loopback hub if present) | Is Account A restored cleanly without re-login? | Pending |
| **E7** | A active | Close client, restore **Snapshot B**, launch client, independently check active account | Verify active account == `B` | Is Account B restored cleanly without re-login? | Pending |
| **E8** | A/B snapshots verified | Repeat `A -> B -> A` 3+ times manually | Record outcomes & any prompts/errors | Is switching repeatable without token invalidation or WAL corruption? | Pending |

---

## 4. Candidate State Component Classification Matrix

Components marked **`Confirmed Present (Role Pending E1–E8)`** have been verified to exist on this Windows machine via read-only zero-secret metadata scan; exact `Required` vs. `Optional` switching necessity still requires live A <-> B diff verification (E1–E8).

| Component / Path | Evidence / Phase 1 Hypothesis | Owner / Process | Format | Sensitivity | Classification | Backup / Restore Strategy |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| Windows Credential Manager: `gemini:antigravity` (`CRED_TYPE_GENERIC`) | **Locally confirmed present** (`Type=1`, `Persist=2`, `621` bytes, `HasUserName=True`). Phase 1: primary auth vault for IDE `>= 2.6.0`. | Antigravity IDE / `agy` | Win32 Generic Credential (Windows-protected per user) | **Critical** | **User-bound**; `Required` (Hypothesis — confirm in E2/E5) | Capture via Win32 `CredReadW`, encrypt at rest with DPAPI `CurrentUser`, restore via `CredWriteW` + readback verify |
| `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb` | **Locally confirmed present** (`1,216,512` bytes; no `-wal`/`-shm` when IDE closed). Phase 1: `ItemTable` auth & userStatus keys. | `Antigravity IDE.exe` | SQLite 3 | **High** | `Required` (Hypothesis — confirm in E2/E5) | Close IDE gracefully, wait for `-wal`/`-shm` exit, snapshot/restore with SHA-256 manifest |
| `%USERPROFILE%\.gemini\antigravity\daemon\hub_<port>.json` | **Locally confirmed present** (~140 bytes each). Phase 1: runtime loopback `pid`, `httpPort`, `csrfToken` for `GetAuthStatus` / `GetUserStatus`. | `agy.exe --hub` | JSON (ephemeral runtime) | **Medium** | **Regenerable** (Read-only validation signal) | Never back up; read at runtime only to verify launched PID's active account |
| `%APPDATA%\Antigravity IDE\User\globalStorage\storage.json` | **Locally confirmed present** (`10,836` bytes). Window & machine telemetry metadata. | `Antigravity IDE.exe` | JSON | **Low–Medium** | `Unknown (Pending E1–E8)` (likely `Machine-bound` / `Optional`) | Do not overwrite unless E5/E6 proves auth binding |
| `%APPDATA%\Antigravity IDE\machineid` & `%USERPROFILE%\.gemini\antigravity\installation_id` | **Locally confirmed present** (`36` bytes each — UUIDs). | Antigravity IDE | Plaintext UUID | **Low** | `Machine-bound` / `Optional` (Pending E1–E8) | Preserve machine identity; do not swap across accounts unless proven required |
| `%APPDATA%\Antigravity IDE\Local State` & `Network\Cookies` | **Locally confirmed present** (`434` bytes & `20,480` bytes). Chromium/Electron `os_crypt` & cookies. | Electron | JSON / SQLite | **High** | `Unknown (Pending E1–E8)` | Check in E2/E5 whether webview cookies change on sign-in |
| `%USERPROFILE%\.gemini\antigravity\conversation_summaries.db` & `brain/` | **Locally confirmed present** (`15.4 MB` + active `-wal`/`-shm`). User conversation history & artifacts. | Antigravity | SQLite / Files | **High** | **Out of Scope (Do NOT Overwrite)** | Never overwrite during account switch (prevents conversation loss) |
| Standalone IDE token file (`ideStandaloneToken`) | **Not observed** in `%LOCALAPPDATA%\Antigravity IDE` or `%USERPROFILE%\.antigravity` (neither folder exists). | `Antigravity IDE.exe` | Unknown | **Critical** | `Unknown (Pending E1–E8)` | Check E1 -> E2 diff for any newly created file under `%APPDATA%` or `%USERPROFILE%\.gemini` |

---

## 5. Manual Recovery Procedure (Before & During E1–E8)

If any experiment leaves the test environment in an inconsistent or signed-out state:

1. **Close all Antigravity processes gracefully** (File -> Exit or close all windows). Confirm in Task Manager that no `Antigravity IDE.exe`, `Antigravity.exe`, or `agy.exe` processes remain.
2. **Wait for SQLite WAL files to disappear** (`state.vscdb-wal` and `state.vscdb-shm`).
3. **Restore the pre-experiment manual copy** of `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb` (and any standalone token file discovered in E2).
4. **If Credential Manager (`gemini:antigravity`) was modified** (only after explicit human approval): restore the saved credential snapshot, or remove the test entry via Windows Credential Manager (`Control Panel -> Credential Manager -> Windows Credentials -> Generic Credentials`) and sign in normally through the official Antigravity UI.
5. **Relaunch Antigravity** and confirm the expected account is active.

---

## 6. Observed E1–E8 Evidence Log

*(To be populated once E1–E8 are executed in the disposable Windows test environment.)*

- **E1 -> E2 diff:** Pending
- **E2 -> E3 diff:** Pending
- **E3 -> E4 diff:** Pending
- **E3 -> E5 diff:** Pending
- **E6 / E7 / E8 restore results:** Pending
- **DPAPI / User-binding / Machine-binding findings:** Pending
