---
trigger: model_decision
description: Apply when researching upstream repositories, analyzing Antigravity storage or internals, or documenting technical evidence and hypotheses.
---

# Rule 03 — Research and Evidence

- **Inspect source before designing:** Always inspect upstream source code before designing a switching implementation.
- **Complete provenance:** Record repository URL, owner, license, branch, inspected commit SHA, last relevant update, and relevant source file paths (with line ranges where possible).
- **Separate facts from guesses:** Clearly distinguish verified facts, hypotheses, and unknowns in all research reports.
- **License review first:** Do not copy or adapt upstream code until license compatibility has been verified and documented.
- **Verify claims:** Do not assume a project works merely because its README claims it does. Reproduce relevant behavior in a controlled, disposable test environment when safe and license-compatible.
- **Critical evaluation:** Treat upstream projects as references, not unquestioned authorities. Document breakages, edge cases, and compatibility risks from issues and pull requests.
