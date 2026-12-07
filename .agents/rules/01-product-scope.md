---
trigger: always_on
---

# Rule 01 — Product Scope

- **Core product:** A local Windows desktop account/profile switcher for Antigravity.
- **First milestone:** Reliable, validated account switching (Account A <-> Account B with backup and rollback), not UI completeness.
- **Solo-maintainable first release:** Keep the design, dependencies, and codebase small and focused.
- **Strict scope discipline:** Do not add features that do not directly support account management, switching, recovery, or diagnostics.
- **No premature extras:** Defer dashboard analytics, charts, theming, cloud sync, multi-device sync, quota scraping, undocumented API integrations, and plugin systems.
- **Verified switch outcomes only:** Never represent a switch as successful until post-restore validation independently confirms the expected account is active.
