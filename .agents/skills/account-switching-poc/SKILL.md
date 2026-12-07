---
name: account-switching-poc
description: >-
  Use this skill when building and validating the minimal Phase 3 two-account proof of concept
  (Account A <-> Account B) with verified backup, post-start validation, and rollback.
---

# Account Switching Proof of Concept (POC)

Prove reliable, repeatable switching between two test accounts (`A` and `B`) using the smallest possible CLI or test harness before building any desktop UI.

## Scope Boundary

- Build only the minimal switching engine and CLI/test harness required to prove A <-> B switching.
- Do not build dashboard screens, charts, account cards, or visual polish.

## Procedure

1. **Define the state bundle from evidence:** Base the exact set of files and OS dependencies on `docs/research/session-storage-map.md`.
2. **Prepare disposable test profiles:** Create isolated test profiles labeled `A` and `B` in the test environment.
3. **Implement the switching state machine:** Follow the documented sequence:
   `Idle -> Preflight -> StopApplication -> BackupCurrentState -> StageTargetState -> ActivateTargetState -> StartApplication -> ValidateTargetAccount -> Completed` (with explicit rollback states on failure).
4. **Save and verify Account A:** Capture `A`'s state and verify backup manifest integrity.
5. **Switch to Account B and validate:** Activate `B`'s state, launch Antigravity, and independently validate that `B` is active using a reliable, non-secret signal. Never infer success solely from filenames, cached labels, process launch, or stale UI.
6. **Switch back to Account A and validate:** Stop Antigravity, switch back to `A`, launch, and independently validate `A`.
7. **Run repeatability test:** Execute the `A -> B -> A` cycle at least 10 consecutive times and record timings and outcomes for each cycle.
8. **Run failure injection and rollback tests:** Inject failures (process refuses to close, backup failure, manifest mismatch, missing snapshot, unsupported version, mid-restore error, launch failure, wrong-account validation, disk full, access denied, user cancellation) and verify deterministic rollback or `RecoveryRequired` output.
9. **Document evidence:** Write `docs/testing/poc-results.md` with exact Antigravity version, Windows version, commands run, cycle timings, pass/fail matrix, manual recovery guide, and remaining risks.

## Verification

- At least 10 consecutive `A -> B -> A` cycles pass with independent account validation.
- All required failure-injection and rollback scenarios behave deterministically.
- Zero credentials or tokens are printed or stored in plaintext by the POC.
