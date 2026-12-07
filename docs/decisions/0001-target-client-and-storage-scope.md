# ADR-0001 — Initial Target Client, .NET LTS Stack, and Candidate Storage Scope

- **Date:** 2026-12-03
- **Status:** Accepted (Phase 2)
- **Deciders:** User + Lead Agent

## Context

Local installation discovery on Windows 11 (`10.0.26300.0`) found two Antigravity desktop clients installed side by side:
1. `Antigravity IDE` **v2.9.0** (`%LOCALAPPDATA%\Programs\Antigravity IDE\Antigravity IDE.exe`)
2. `Antigravity` **v2.36.0** (`%LOCALAPPDATA%\Programs\Antigravity\Antigravity.exe`)

A read-only, zero-secret metadata scan confirmed:
- Windows Credential Manager contains generic credential target `gemini:antigravity` (`Type=1`, `Persist=2`, `BlobSize=621`, `HasUserName=True`).
- `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb` (`1,216,512` bytes) and `storage.json` (`10,836` bytes) exist, with no `-wal`/`-shm` files when Antigravity IDE is closed.
- `%USERPROFILE%\.gemini\antigravity\daemon\hub_<port>.json` exists for runtime loopback hub discovery, alongside `conversation_summaries.db` (which must not be overwritten during account switching).

## Decision

1. **Initial Target Client:** Target **`Antigravity IDE 2.9.0`** first for Phase 3 POC and Phase 4 reliability hardening. Defer `Antigravity 2.36.0` until `Antigravity IDE` passes all reliability gates (version-adapter architecture will make adding it later clean).
2. **.NET Runtime / SDK:** Standardize on **`.NET 10.0` LTS** (installed SDK `10.0.301`, `net10.0-windows` for Windows/WPF projects and `net10.0` for WPF-independent core logic).
3. **Candidate State Bundle for POC:**
   - **Windows Credential Manager (`gemini:antigravity`)** via Win32 `Advapi32.dll` (`CredReadW` / `CredWriteW` / `CredDeleteW`), protected at rest via Windows DPAPI (`ProtectedData` `CurrentUser`) inside an ACL-restricted local backup directory.
   - **`%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb`** — verified snapshot/restore of auth-related `ItemTable` keys (or full `state.vscdb` only after WAL checkpoint verification), never touching `%USERPROFILE%\.gemini\antigravity\conversation_summaries.db` or `brain/`.
   - **Independent Post-Start Validation:** Query the freshly launched Antigravity IDE's descendant hub via `~/.gemini/antigravity/daemon/hub_<port>.json` (`GetAuthStatus` + `GetUserStatus`).
4. **No Custom OAuth:** Never implement custom Google OAuth login or token minting; only snapshot and restore local state produced by official Antigravity sign-in.

## Consequences & Remaining Risks

- Live `A <-> B` two-account diff (E1–E8) has not yet been executed in a dedicated Windows test user account (`agy-test`), so whether any additional file (such as `ideStandaloneToken`, `Local State`, or `storage.json`) is required for `Antigravity IDE 2.9.0` must be confirmed during live two-account validation before marking switching production-ready.
- Modifying Windows Credential Manager (`gemini:antigravity`) affects the Windows user's active Antigravity session; Phase 3 automated tests must run against isolated/mocked stores first, and any live Credential Manager test requires explicit human approval and a verified pre-switch backup.
