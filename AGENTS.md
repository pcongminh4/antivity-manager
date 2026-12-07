# Antigravity Account Manager — Agent Operating Guide

This workspace implements **Antigravity Account Manager**, a local Windows desktop application (C# / .NET, WPF, SQLite) for managing multiple Antigravity account profiles and switching between them safely while preserving usable sign-in state.

## Mandatory Development Principle

**Rules and skills first -> upstream research -> session-state investigation -> two-account proof of concept -> reliability hardening -> desktop application.**

Do not build the dashboard or application UI before the switching engine passes the Phase 3 POC and Phase 4 reliability gates.

## Always-Active Directives

1. **Read rules and skills first:** Before starting any task, read the relevant rule files in `.agents/rules/` and invoke the matching skill in `.agents/skills/`.
2. **Follow phase order and gates:** Check `docs/phase-status.md` before starting work. Never start a phase until the previous phase's exit criteria are met and approved.
3. **Never skip research or POC criteria:** Do not assume undocumented Antigravity storage paths, formats, or credential mechanisms. Verify every hypothesis with evidence.
4. **Never build the dashboard early:** No dashboard pages, charts, account cards, animations, or visual polish during Phases 0-4.
5. **Protect active state:** Never overwrite live Antigravity state without a verified backup and rollback plan.
6. **Protect secrets:** Never log, print, commit, store in plaintext SQLite, or upload session tokens, cookies, passwords, credentials, or raw authentication databases.
7. **Record decisions and evidence:** Record architectural and risk decisions in `docs/decisions/`. Update `docs/phase-status.md` and test evidence after each task. Do not claim a feature works without running tests and capturing evidence.

## Execution Protocol

For every task:
1. State the current phase and target gate.
2. Read relevant rules and invoke the relevant skill.
3. Inspect existing files before creating or modifying them.
4. Present a concise plan for non-trivial changes.
5. Make the smallest change that satisfies the task.
6. Run relevant tests and report exact commands and results.
7. Update documentation and `docs/phase-status.md`.
8. List remaining risks and unknowns.
9. Stop at phase gates and wait for human approval.

## Actions Requiring Explicit Human Approval

Stop and ask the user before:
- Reading or modifying the user's only active Antigravity profile.
- Deleting or overwriting any profile or backup.
- Running an unreviewed third-party account-switching executable.
- Modifying Windows Credential Manager entries.
- Performing a restore from an unverified backup.
- Enabling switching for an Antigravity version that has not passed compatibility tests.
- Uploading any diagnostic data outside the local machine.
