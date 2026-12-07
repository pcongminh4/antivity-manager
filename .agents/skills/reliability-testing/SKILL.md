---
name: reliability-testing
description: >-
  Use this skill when testing account switching reliability, backup/restore integrity,
  failure injection, rollback recovery, version compatibility, log redaction, or release readiness.
---

# Reliability Testing

Validate that switching, backup, restore, and rollback behave safely and deterministically under both normal operation and injected failures.

## Procedure

1. **Derive test cases from failure modes:** Build a test matrix covering:
   - Normal switches (`A -> B`, `B -> A`, 10+ consecutive round trips)
   - Process states (Antigravity already closed, running and closes cleanly, refuses to close)
   - Backup failures (backup write failure, manifest/hash mismatch, disk full, permission denied)
   - Snapshot/compatibility issues (missing target snapshot, unsupported/unknown Antigravity version, missing storage paths)
   - Restore and launch failures (mid-restore failure, launch failure, wrong-account post-start validation)
   - User cancellation before activation
   - Rollback success and rollback failure (`RecoveryRequired` with actionable manual steps)
2. **Use isolated test environments:** Run tests against disposable copies or dedicated Windows test profiles. Never execute destructive failure injection against the user's primary Antigravity profile.
3. **Inject failures at every state-changing step:** Verify that each failure leaves the last known-good state recoverable and never corrupts saved backups.
4. **Test repeated switching and restarts:** Confirm state stability across repeated switches and full application restarts.
5. **Verify log and artifact redaction:** Inspect generated logs, error messages, and diagnostic outputs to confirm zero tokens, cookies, passwords, or credential blobs appear.
6. **Produce the reliability report:** Write and update `docs/testing/reliability-matrix.md` with exact test commands, environment details, pass/fail status, and reproducible steps.
7. **Enforce release gate:** Block progression to Phase 5 (UI) or Phase 7 (Release) if any critical safety, rollback, or redaction test fails.

## Verification

- Every critical failure-injection scenario has a recorded, reproducible test result in `docs/testing/reliability-matrix.md`.
- Redaction checks pass with zero secret leakage.
- Manual recovery steps are verified to be clear and usable by a non-developer.
