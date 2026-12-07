# ADR-0002 — Multi-Client Support (Antigravity Desktop 2.36.0) & System Tray UX

- **Date:** 2026-12-07
- **Status:** Accepted (Phase 5 Enhancement)
- **Deciders:** User + Lead Agent

## Context

After verifying Phase 5 MVP locally, the user requested three local-use improvements:
1. Support `Antigravity` Desktop (`v2.36.0`) alongside `Antigravity IDE` (`v2.9.0`).
2. Minimize to Windows System Tray with right-click quick account switching.
3. Cleaner, more compact UI/UX and a 1-click Release build with Desktop/Start Menu shortcuts.

Inspection of the Phase 2 zero-secret inventory (`LiveReadOnlyBaseline.json`) confirmed that `%APPDATA%\Antigravity` (v2.36.0) does not use `User\globalStorage\state.vscdb`; instead it stores `%APPDATA%\Antigravity\app_storage.json` alongside the shared Windows Credential Manager target `gemini:antigravity` and `%USERPROFILE%\.gemini\antigravity\daemon\hub_<port>.json`.

## Decision

1. **Multi-Client Context (`ClientTargetContext`):** Allow selecting between `Antigravity IDE` (`2.9.0`, `state.vscdb`) and `Antigravity` (`2.36.0`, `app_storage.json`) directly in the app header, backed by `CompatibilityRegistry`.
2. **System Tray via Built-In Windows Forms (`NotifyIcon`):** Enable `<UseWindowsForms>true</UseWindowsForms>` in `AntigravityAccountManager.App.csproj` to provide a native Windows System Tray icon and dynamic right-click Quick Switch menu with zero third-party UI NuGet dependencies.
3. **Compact UI/UX:** Redesign `MainWindow.xaml` with a clean top header (client selector, compatibility badge, live preflight timestamp), left-nav sidebar for the 5 MVP views, and quick-open folder buttons in Settings.
