---
trigger: model_decision
description: Apply when designing or implementing C#/.NET application code, WPF UI, MVVM, SQLite persistence, or Windows infrastructure adapters.
---

# Rule 04 — Architecture and Code

- **Stack:** Use C# and the current supported .NET LTS SDK selected at project initialization; record the exact SDK and runtime version.
- **UI separation:** Use WPF for the Windows desktop UI and MVVM for presentation separation. Keep the switching engine completely independent of WPF.
- **Modular monolith:** Prefer a small, cohesive modular monolith over microservices or over-engineered Clean Architecture layers.
- **Meaningful boundaries:** Use interfaces at real operational boundaries: process control, storage discovery, backup, restore, validation, and persistence.
- **SQLite boundaries:** Use SQLite strictly for non-secret application metadata (accounts, profiles, backup manifests, switch history, settings). Never use SQLite as an unencrypted container for session secrets. Use parameterized SQL and versioned migrations.
- **Windows adapters:** Isolate OS-specific operations (processes, filesystem, ACLs, DPAPI, Credential Manager) behind Windows infrastructure adapters.
- **Async and logging:** Use asynchronous APIs with `CancellationToken` for process and file operations where appropriate. Use structured, redacted logging.
- **Dependency discipline:** Do not add a third-party NuGet package or dependency without documenting its maintenance benefit and license.
