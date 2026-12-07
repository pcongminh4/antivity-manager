---
name: session-storage-investigation
description: >-
  Use this skill when identifying where Antigravity stores account, profile, authentication,
  or application state on Windows and mapping dependencies between app storage and OS credentials.
---

# Session Storage Investigation

Safely map where Antigravity stores local account and session state on Windows without exposing credentials or risking the user's primary Antigravity profile.

## Safety Prerequisites

- Work on a dedicated Windows test user account or disposable Windows environment.
- Use test accounts controlled by the developer (label them with aliases such as `A` and `B`).
- Never run destructive experiments against the user's only active Antigravity profile; pause and ask for human approval before touching live user data.
- Make a manual recovery copy before starting any experiment.
- Never inspect, dump, log, or publish raw secret values, tokens, cookies, or credential blobs.

## Procedure

1. **Record environment baseline:** Document exact Antigravity version, installation type and path, Windows version, and test account aliases (`A` and `B`).
2. **Capture pre-sign-in baseline (E1):** Launch Antigravity while signed out and inventory created files, directories, timestamps, sizes, and non-secret structural metadata.
3. **Sign in as Account A (E2-E4):**
   - Sign in as `A` and diff metadata against baseline (E2).
   - Restart Antigravity and verify which state persists (E3).
   - Preserve a verified test snapshot of `A` before signing out.
   - Sign out normally and record what is removed vs. retained (E4).
4. **Sign in as Account B (E5):** From a clean test state, sign in as `B` and compare metadata/structural differences against `A` to identify account-specific components.
5. **Identify OS credential dependencies:** Check for candidate registry keys, Windows Credential Manager entries, and DPAPI-protected blobs without dumping secret values. Determine whether data is user-bound, machine-bound, DPAPI-protected, or encrypted.
6. **Use safe metadata only:** Record file paths, SHA-256 hashes, timestamps, file sizes, and redacted schema/key names rather than secret contents.
7. **Test isolated restoration (E6-E8):**
   - Restore `A`'s snapshot, launch Antigravity, and validate `A` is active (E6).
   - Restore `B`'s snapshot, launch Antigravity, and validate `B` is active (E7).
   - Repeat switching to check repeatability (E8).
8. **Classify every component:** For each candidate storage item, classify it as `Required`, `Optional`, `Machine-bound`, `User-bound`, `Regenerable`, or `Unknown`, with location, owner/process, format, sensitivity, observed changes, backup/restore behavior, and evidence.
9. **Document unknowns and stop if unsafe:** Write `docs/research/session-storage-map.md`. If the required authentication state cannot be safely and reliably identified or restored, stop and report the blocker before proceeding.

## Verification

- Confirm `docs/research/session-storage-map.md` contains zero secret values or raw credential dumps.
- Confirm every state component has an evidence-backed classification or is explicitly marked `Unknown`.
- Confirm a manual recovery procedure is documented.
