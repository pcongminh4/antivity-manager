---
name: safe-profile-backup-restore
description: >-
  Use this skill when designing, implementing, or testing Antigravity profile snapshots,
  backups, staging, atomic restore, retention policies, or rollback mechanisms.
---

# Safe Profile Backup and Restore

Implement and verify transactional, non-destructive backup, restore, and rollback operations for Antigravity account profiles.

## Procedure

1. **Ensure Antigravity is stopped:** Confirm all relevant Antigravity processes have exited before reading or modifying files that may be locked or actively written. Abort without touching state if the process cannot be safely stopped.
2. **Verify paths and version:** Confirm target storage paths exist and match a supported Antigravity version. Refuse risky operations on unknown versions by default.
3. **Create backup in a unique temporary directory:** Copy the required state bundle into an isolated temporary location under the ACL-restricted backup root. Preserve required directory structure and metadata.
4. **Generate and verify a redacted manifest:** Record backup ID, source profile ID, Antigravity version, creation timestamp, included relative paths, file sizes, SHA-256 hashes, and completion status. Never store secret values in the manifest.
5. **Never merge profiles:** Treat each account profile snapshot as an isolated unit. Never merge files or database records from two different accounts.
6. **Stage before activating:** Restore target profile files to a staging location first when feasible, and verify the staged snapshot's manifest and integrity before replacing active state.
7. **Preserve previous active state:** Keep the pre-switch active state intact until the target profile is activated, Antigravity launches, and post-start account validation succeeds.
8. **Implement deterministic rollback:** If staging, activation, launch, or validation fails, stop Antigravity, restore the preserved previous state, restart if appropriate, and verify recovery. If rollback cannot be verified, enter a `RecoveryRequired` state with clear manual recovery steps.
9. **Enforce safe retention:** Clean up temporary staging files only after commit. Retain a bounded number of backups per documented policy, and never auto-delete the last known-good backup.
10. **Add automated tests:** Write tests for backup creation, manifest verification, corrupted/partial backup detection, restore failure, and rollback verification.

## Verification

- Confirm backup integrity checks catch missing, truncated, or modified files without exposing file contents.
- Confirm failed restore/activation leaves the previous known-good state recoverable.
- Confirm logs and manifests contain no secrets.
