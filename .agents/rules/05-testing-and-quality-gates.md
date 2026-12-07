---
trigger: model_decision
description: Apply when writing or running tests, validating state-changing operations, testing failure and recovery paths, or evaluating phase gates.
---

# Rule 05 — Testing and Quality Gates

- **Comprehensive state-change coverage:** Every state-changing operation must have tests covering success, failure, cancellation, and recovery.
- **Safe test environments:** Test against disposable copies or a dedicated Windows test user profile first. Never run destructive experiments against the user's only active Antigravity profile.
- **Mandatory failure matrix:** Test process-running and process-stopped scenarios, partial backup, partial restore, disk-full, permission-denied, and unsupported-version scenarios.
- **Atomic user experience:** A switch must be atomic from the user's perspective: either the target profile is independently validated, or the previous known-good state is restored.
- **Redacted evidence:** Keep all test evidence, logs, and reports completely free of secrets.
- **Evidence-based gates:** No phase is complete based on compilation alone; tests must be executed and results documented.
