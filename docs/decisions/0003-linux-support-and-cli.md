# ADR-0003 — Linux Support Architecture & Cross-Platform CLI

- **Date:** 2026-12-07
- **Status:** Accepted
- **Deciders:** User + Lead Agent

## Context

The Windows desktop app (`AntigravityAccountManager.App`) uses WPF and Windows Forms (`net10.0-windows`), which are Windows-only. The user requested Linux support (Ubuntu/Debian/Fedora) targeting both `Antigravity IDE (2.6+)` and `Antigravity Desktop (2.36+)` via a cross-platform CLI while keeping the Windows WPF app unchanged.

## Decision

1. **Multi-target `AntigravityAccountManager.Infrastructure` (`net10.0;net10.0-windows`):**
   - On Windows: continues using Win32 `Advapi32.dll` (`CredReadW`/`CredWriteW`), Windows DPAPI (`Crypt32.dll`), and NTFS ACLs.
   - On Linux:
     - **Credential Store (`LinuxSecretToolCredentialStore`):** Uses `secret-tool` (libsecret / GNOME Keyring) with attributes `service=gemini`, `account=antigravity` (matching `gemini:antigravity`). Secrets are passed strictly over `stdin` (never command-line arguments) to prevent exposure in `/proc/<pid>/cmdline`.
     - **At-Rest Backup Protection (`LinuxAesGcmSecretProtector`):** Uses standard .NET `System.Security.Cryptography.AesGcm` (256-bit key, random 12-byte nonce, 16-byte authentication tag) with a per-user master key stored at `~/.local/share/AntigravityAccountManager/.master.key` restricted via POSIX `0600` (`UserRead | UserWrite`), inside a `0700` directory.
     - **Storage Discovery (`LinuxAntigravityStorageDiscovery`):** Resolves `$XDG_CONFIG_HOME` (default `~/.config`):
       - `Antigravity IDE`: `~/.config/Antigravity IDE/User/globalStorage/state.vscdb`
       - `Antigravity`: `~/.config/Antigravity/app_storage.json`
       - Hub discovery: `~/.gemini/antigravity/daemon/hub_<port>.json`
     - **Process Control (`LinuxAntigravityProcessController`):** Graceful `SIGTERM` (`kill -TERM`) with timeout wait; never sends `SIGKILL` by default to prevent SQLite WAL corruption.
2. **Cross-Platform CLI (`AntigravityAccountManager.Cli` on `net10.0`):**
   - Provides `preflight`, `list`, `capture`, `switch`, `next`, `backups`, `verify`, `activity` on both Linux and Windows terminals.

## Remaining Verification Note

- Linux adapters and AES-256-GCM encryption are unit-tested on .NET 10 and cross-compiled for `linux-x64`. Live two-account (`A <-> B`) switching on an actual Ubuntu/Debian/Fedora desktop with GNOME Keyring (`libsecret-tools`) should be verified on the target Linux machine before relying on it with primary accounts.
