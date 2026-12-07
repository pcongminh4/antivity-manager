---
name: dotnet-wpf-engineering
description: >-
  Use this skill when implementing C#/.NET application code, WPF views/ViewModels, MVVM bindings,
  or Windows infrastructure adapters after the Phase 3 POC and Phase 4 reliability gates pass.
---

# .NET and WPF Engineering

Build maintainable, testable C#/.NET and WPF desktop application code following a small modular monolith structure.

## Prerequisites

- Verify `docs/phase-status.md` confirms the Phase 3 POC and Phase 4 reliability gates are complete before creating WPF UI screens.

## Procedure

1. **Inspect existing solution first:** Review existing projects, namespaces, and conventions before adding files or changing structure. Record the exact .NET LTS SDK and runtime version.
2. **Keep core logic independent of WPF:** Place account management, switching orchestration, backup/restore contracts, and validation logic in `AntigravityAccountManager.Core` with zero WPF dependencies.
3. **Use MVVM cleanly:** Keep Views (`*.xaml`) free of business logic; bind commands, state, and progress reporting to ViewModels in `AntigravityAccountManager.App`.
4. **Isolate Windows infrastructure:** Place process control, filesystem operations, Windows ACLs, DPAPI/Credential Manager, Antigravity version detection, and SQLite persistence in `AntigravityAccountManager.Infrastructure`.
5. **Keep composition simple:** Use dependency injection only where it improves composition and testability. Avoid unnecessary abstraction layers or per-feature projects.
6. **Write resilient async code:** Pass `CancellationToken` through long-running process and I/O operations. Handle process timeouts, file locks, and IO exceptions explicitly.
7. **Enforce code quality:** Enable nullable reference types and .NET analyzers. Keep public APIs and classes small, focused, and intention-revealing.
8. **Use structured, redacted logging:** Log operation steps, durations, and failure categories without ever logging secrets, tokens, or raw credential data.
9. **Add tests with every change:** Write unit and integration tests for each new behavior in `AntigravityAccountManager.Tests`, and add a short decision note in `docs/decisions/` for non-obvious design choices.

## Verification

- `dotnet build` succeeds with zero errors and no unaddressed analyzer warnings.
- `dotnet test` passes for all unit, integration, and recovery tests.
- Core switching tests run without launching WPF.
