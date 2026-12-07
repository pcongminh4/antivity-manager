---
name: upstream-project-research
description: >-
  Use this skill when inspecting GitHub repositories, community Antigravity account switchers,
  undocumented storage behavior, or implementation alternatives before designing switching logic.
---

# Upstream Project Research

Perform evidence-based source code research on existing Antigravity account switchers and related community tools before designing or implementing any switching mechanism.

## Procedure

1. **Verify repository identity:** Confirm each candidate repository URL, owner, branch, default license, latest release/version, and maintenance signals (recent commits, open issues, activity). Never guess repository identities from display names.
2. **Check license compatibility:** Record the exact license and whether code reuse, adaptation, or clean-room reference is permitted. Do not copy any code before license review is complete.
3. **Inspect project structure and README:** Note claimed capabilities, supported Antigravity versions, and supported Windows versions, treating README claims as unverified hypotheses until proven in code.
4. **Trace the complete switch sequence in source code:** Locate and read the actual implementation for:
   - Antigravity process discovery, shutdown, and startup
   - Storage path discovery (files, directories, registry, Credential Manager / DPAPI)
   - Profile snapshot/backup, restore, copy/move/patch/merge behavior, and rollback
   - Post-restart active account validation
   Do not stop at UI button handlers; trace down to OS and file-level operations.
5. **Identify Windows-specific assumptions:** Document OS dependencies, file-locking behavior, elevation requirements, DPAPI user/machine scope, and hardcoded paths.
6. **Review issues and pull requests:** Inspect open and closed issues/PRs for account loss, login loops, corruption, or breakages after Antigravity updates.
7. **Compare at least two implementations:** Cross-check at least two candidate projects beyond their READMEs.
8. **Optional controlled reproduction:** Run a candidate tool only in a disposable test environment if safe and license-compatible, and only after obtaining human approval for unreviewed third-party executables.
9. **Produce the research report:** Write `docs/research/upstream-projects.md` containing:
   - Executive summary
   - Repository and license table with exact inspected commit SHAs
   - Relevant source files, functions, and line ranges
   - Sequence diagrams for save, switch, restore, and rollback
   - Storage components handled by each project
   - Comparison table of verified facts, unverified claims, risks, and reusable ideas
   - Approaches worth adopting vs. approaches to avoid
   - Recommended implementation strategy and unanswered questions

## Verification

- Confirm at least two candidate repositories were inspected at the source-code level with recorded commit SHAs.
- Confirm verified facts, hypotheses, and unknowns are clearly separated.
- Confirm no secrets, tokens, or unreviewed copied code appear in the report.
