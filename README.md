# Antigravity Account Manager

A local, security-first account profile switcher for **Google Antigravity** (`Antigravity IDE 2.6+` and `Antigravity Desktop 2.36+`) built with **.NET 10 (C#)**, **WPF (Windows)**, **Cross-Platform CLI (`agym`, Linux & Windows)**, and **SQLite**.

## Features

- **Transactional Account Switching:** Graceful shutdown (no force-kill to avoid SQLite WAL corruption), verified SHA-256 pre-switch backup, staging, atomic activation, independent post-start validation via local loopback hub, and automatic rollback (with non-developer manual recovery steps if rollback fails).
- **Multi-Client & 2.x Version Range Support:** Supports `Antigravity IDE` (`2.6.0`–`2.x`, `state.vscdb` + `gemini:antigravity`) and `Antigravity` Desktop (`2.36.0`–`2.x`, `app_storage.json` + `gemini:antigravity`), while refusing unknown major versions by default.
- **Windows Desktop App (`AntigravityAccountManager.App`):**
  - Clean 5-screen WPF/MVVM UI (`Switch`, `Accounts`, `Backups`, `Activity`, `Settings`).
  - System Tray (`NotifyIcon`) with right-click quick-switch menu.
  - Custom `#1, #2, #3...` ordering (`▲ Up` / `▼ Down`) for 1-click `Switch to Next Account`.
  - Instant live **English / Vietnamese (`EN ⇄ VI`)** language toggle.
- **Linux & Cross-Platform CLI (`agym`):**
  - Uses GNOME Keyring / `secret-tool` (secrets passed via `stdin` only) and standard AES-256-GCM with POSIX `0600`/`0700` permissions.
- **Strict Local-Only Privacy:** No cloud sync, no custom Google OAuth login, no passwords, no secrets in SQLite or redacted JSONL logs.

## Quick Start

### Windows (WPF Desktop)
```powershell
dotnet build src/AntigravityAccountManager.sln -c Release
.\scripts\Create-Shortcuts.ps1
```

### Linux (CLI `agym`)
Requires `.NET 10 SDK` and `libsecret-tools` (`sudo apt install libsecret-tools` or `sudo dnf install libsecret`):
```bash
dotnet build src/AntigravityAccountManager.Cli/AntigravityAccountManager.Cli.csproj -c Release
agym preflight --client "Antigravity"
agym capture --label acc1 --email you@gmail.com --client "Antigravity"
agym list
agym next --client "Antigravity"
```

### Run Tests
```powershell
dotnet test src/AntigravityAccountManager.Tests/AntigravityAccountManager.Tests.csproj -c Release
```
