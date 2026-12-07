---
trigger: always_on
---

# Rule 06 — UI Deferral

- **Hard gate on UI work:** Do not create dashboard pages, charts, account cards, animations, navigation shells, or visual polish during Phases 0-4.
- **Early-phase harnesses only:** During Phases 1-4, use automated test harnesses, redacted logs, and a minimal CLI or diagnostic screen only when strictly necessary to test the switching engine.
- **Entry criteria for WPF UI:** Desktop application UI work (Phase 5) begins only after the switching engine has a documented contract, passes the Phase 3 POC gate, and passes the Phase 4 reliability and compatibility gate.
