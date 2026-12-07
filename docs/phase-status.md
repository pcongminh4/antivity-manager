# Phase Status & Gate Tracker

> **Current Phase:** Phase 5 — Core Desktop Application (MVP) (Gate Ready — Runnable WPF App Built & 30/30 Tests Passing)
> **Hard Rule:** Do not build the dashboard or WPF UI during Phases 0–4. Do not start a phase until the previous phase's exit criteria are met and approved.

---

## Phase 0 — Rules and Skills First ✅ Approved

**Goal:** Establish the project's agent operating system (`AGENTS.md`, `.agents/rules/`, `.agents/skills/`, and `docs/`).

**Gate:** Agent customizations validated; no application UI or switching implementation started.

### Acceptance Criteria
- [x] `AGENTS.md` exists and explains the project workflow.
- [x] Six focused rules exist under `.agents/rules/` with valid YAML frontmatter and `trigger` metadata.
- [x] Seven focused skills exist under `.agents/skills/<skill-name>/SKILL.md` with valid metadata, descriptions, and procedures.
- [x] Agent can discover the workspace rules and skills in Antigravity (or manual verification steps completed).
- [x] Agent can explain the difference between a rule and a skill.
- [x] No application UI or switching implementation has been started.
- [x] `docs/phase-status.md` tracks gates and decisions.
- [x] Human approval received to proceed to Phase 1.

---

## Phase 1 — Repository and Upstream Research ✅ Approved

**Goal:** Inspect candidate community implementations (`binhake/antigravity-account-switcher`, `Draculabo/AntigravityManager`, `AntigravityAccManager`, `Antigravity Account Switcher Extension`) and produce `docs/research/upstream-projects.md`.

**Gate:** Evidence-based implementation hypothesis; no switching code implemented.

### Acceptance Criteria
- [x] At least two candidate implementations inspected beyond their README with exact commit SHAs recorded (4 inspected: `Draculabo/AntigravityManager`, `Ron-Niri/AntigravityAccManager`, `BoyGR/antigravity-account-switcher`, `Doomd/antigravity-account-switcher`; `binhake/antigravity-account-switcher` verified 404).
- [x] Complete switching sequence explained for at least one implementation (sequence diagrams and line-level traces documented in `docs/research/upstream-projects.md`).
- [x] License implications verified and documented before any code reuse (CC BY-NC-SA 4.0 vs Apache-2.0 vs MIT; zero code copied).
- [x] Proposed state bundle supported by source evidence or explicitly marked as a hypothesis.
- [x] Unknowns and compatibility risks explicitly listed in `docs/research/upstream-projects.md`.
- [x] Human approval received to proceed to Phase 2.

---

## Phase 2 — Local Storage and Session Investigation ✅ Approved (Read-Only Baseline; Live E1–E8 Deferred to Disposable Test User)

**Goal:** Conduct disposable Windows experiments (E1–E8) to map Antigravity's local storage and OS credential dependencies into `docs/research/session-storage-map.md`.

**Gate:** No secrets exposed; backup scope and credential dependencies understood.

### Acceptance Criteria
- [x] Candidate state components documented and locally confirmed present (`gemini:antigravity` in Windows Credential Manager, `%APPDATA%\Antigravity IDE\User\globalStorage\state.vscdb`, `%USERPROFILE%\.gemini\antigravity\daemon\hub_<port>.json`).
- [x] Credential / DPAPI dependencies understood at metadata level (`CRED_TYPE_GENERIC`, `Persist=2`, user-bound); exact A vs B diff deferred to dedicated Windows test user.
- [ ] Account A and Account B live test snapshots executed in dedicated Windows test user (disposable harness snapshots verified in Phase 3).
- [x] Backup completeness can be checked without reading secret contents (SHA-256 + byte-size manifest verified via `Collect-StorageInventory.ps1`).
- [x] Safe restore and manual recovery procedure documented in `docs/research/session-storage-map.md`.
- [x] No unsupported assumption treated as fact, and zero secrets in reports/logs.
- [x] Human approval received to proceed to Phase 3.

---

## Phase 3 — Minimal Two-Account Proof of Concept (POC) ✅ Approved

**Goal:** Build the smallest CLI/test harness proving repeatable `A <-> B` switching with verified backup, post-start validation, failure injection, and rollback. Document results in `docs/testing/poc-results.md`.

**Gate:** Repeatable switch and rollback proven; no dashboard built.

### Acceptance Criteria
- [x] `A -> B` and `B -> A` succeed in the disposable test environment (real filesystem + Windows DPAPI + SHA-256 manifests).
- [x] At least 10 consecutive `A -> B -> A` round trips pass (verified in both xUnit E2E test and `PocCli --simulate-poc`, 20/20 switches).
- [x] Active account is independently validated after every switch (`IAccountStateValidator`; loopback hub adapter implemented).
- [x] No credentials printed or persisted in plaintext by the POC (DPAPI `CurrentUser` + `SecretRedactor` verified by automated tests).
- [x] Failed switch restores the previous known-good state (verified for mid-restore, launch, and wrong-account failures).
- [x] All 17 required failure-injection scenarios produce deterministic, understandable outcomes (21/21 xUnit tests pass, 0 warnings).
- [x] Manual recovery guide exists (`docs/testing/poc-results.md` + `RecoveryRequired` result steps).
- [x] Tested Antigravity version (`Antigravity IDE 2.9.0`) and Windows environment (`10.0.26300.0`, `.NET 10.0.301`) recorded in `docs/testing/poc-results.md`.
- [x] Human approval received to proceed to Phase 4.

---

## Phase 4 — Reliability and Compatibility Hardening ✅ Approved

**Goal:** Harden transactional switching, backup verification, version compatibility checks, rollback/recovery, and redacted logging. Document results in `docs/testing/reliability-matrix.md`.

**Gate:** All critical safety tests pass before any WPF UI work starts.

### Acceptance Criteria
- [x] All critical POC and failure-injection tests pass (27/27 xUnit tests pass, 0 warnings, 0 errors).
- [x] Backup retention, verification, and rollback (including post-rollback account validation and concurrency guard) are independently tested.
- [x] Unknown/unsupported Antigravity versions are handled safely (`CompatibilityRegistry` refuses unknown/untested versions by default).
- [x] Logs and diagnostics are verified to be redacted (`RedactedFileLogger` + `SecretRedactor` tested on tokens, JWTs, Bearer headers, and exceptions).
- [x] Recovery instructions are documented and usable by a non-developer (`docs/testing/reliability-matrix.md`).
- [x] No destructive operation can run without a valid recovery point (pre-switch verified backup required; retention never auto-deletes last known-good backup).
- [x] Human approval received to proceed to Phase 5 (WPF Desktop MVP).

---

## Phase 5 — Core Desktop Application (MVP) (Gate Ready)

**Goal:** Build the minimal WPF/MVVM + SQLite desktop application around the validated switching engine (Accounts, Switch, Backups, Settings, Activity).

**Gate:** All core user journeys pass with tests and no secrets in SQLite or logs.

### Acceptance Criteria
- [x] Solution structure follows small modular monolith (`App`, `Core`, `Infrastructure`, `Tests`, plus `PocCli`) with switching engine independent of WPF.
- [x] Five MVP screens implemented: Accounts, Switch, Backups, Settings, Activity (`MainWindow.xaml` + `MainWindowViewModel.cs`).
- [x] SQLite stores non-secret metadata only, with parameterized SQL, `PRAGMA foreign_keys = ON`, WAL mode, corruption check, and versioned migrations (`docs/architecture/sqlite-schema.md`).
- [x] Unit, integration, and recovery tests cover all core user journeys (30/30 xUnit tests pass).
- [ ] Human approval received to proceed to Phase 6 or Phase 7.

---

## Phase 6 — Optional Features (Post-MVP)

**Goal:** Evaluate and optionally implement post-MVP enhancements (quota/status monitoring if permitted, update detection, retention management, config export/import, redacted diagnostics bundle).

**Gate:** Separate feasibility and policy review per feature.

### Acceptance Criteria
- [ ] Separate feasibility and policy review recorded in `docs/decisions/` before implementing any optional feature.
- [ ] No scraping of private endpoints or fragile undocumented UI dependencies without explicit risk approval.

---

## Phase 7 — Release Preparation

**Goal:** Prepare clean-machine verified installer, documentation, recovery guide, license notices, and release checklist.

**Gate:** Clean-machine acceptance and full release checklist passed.

### Acceptance Criteria
- [ ] Clean Windows environment installation tested.
- [ ] Supported Antigravity versions documented and visible to the user.
- [ ] First-run detection works.
- [ ] Backup location and Windows ACL permissions verified.
- [ ] `A -> B -> A` round-trip test passes.
- [ ] Failure and rollback tests pass.
- [ ] Recovery guide included.
- [ ] No secrets appear in logs, crash reports, or support bundles.
- [ ] Uninstaller does not delete user backups without explicit consent.
- [ ] License notices included for third-party dependencies and reused code.

---

## Decision Log Index

Record non-trivial architectural, security, and compatibility decisions under `docs/decisions/`:

| ID | Date | Decision | Status | Link |
| :--- | :--- | :--- | :--- | :--- |
| ADR-0001 | 2026-12-03 | Target `Antigravity IDE 2.9.0` first, `.NET 10.0` LTS, candidate dual-store (`gemini:antigravity` + `state.vscdb`) | Accepted | [0001-target-client-and-storage-scope.md](decisions/0001-target-client-and-storage-scope.md) |
