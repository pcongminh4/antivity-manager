---
trigger: always_on
---

# Rule 02 — Security and Privacy

- **High-sensitivity data:** Treat all Antigravity account/session files, authentication databases, and Windows credentials as highly sensitive.
- **No passwords:** Never collect, prompt for, or store Google passwords.
- **Zero secret exposure:** Never display, log, print, commit, or persist in plaintext any access tokens, refresh tokens, cookies, authorization headers, secret values, or raw credential blobs.
- **Local-only storage:** Do not transmit account, session, or diagnostic data to any remote server. Keep backups local by default.
- **Platform protection:** Use Windows-supported protection (such as DPAPI) where appropriate, and document exactly what is protected and under which Windows user context.
- **Filesystem permissions:** Restrict access to the application's data and backup directories using appropriate Windows ACLs.
- **Explicit confirmation:** Never silently delete or overwrite an existing profile or backup. Require explicit user confirmation for destructive actions.
- **No auth bypasses:** Never attempt to automate Google login or bypass Google authentication, MFA, CAPTCHA, device security, or Antigravity access controls.
- **Disclose internal dependencies:** If any mechanism depends on unsupported Antigravity internals, explicitly document the compatibility and security implications.
