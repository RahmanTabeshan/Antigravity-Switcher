---
name: account-switcher
description: Quick shortcut to Antigravity Switcher desktop app for viewing saved accounts, quota summaries, opening the desktop switcher, or safely switching accounts.
---

# Account Switcher

This global plugin is a lightweight shortcut into the standalone **Antigravity Switcher.exe** desktop application. It never reads or exposes any tokens, cookies, or credential files.

Available MCP tools:
- `open_account_switcher`: Opens the compact Account Switcher shortcut view in the side pane or sidebar.
- `open_switcher`: Launches the native `Antigravity Switcher.exe` desktop window.
- `list_accounts`: Lists saved account emails, active status, and cached quota percentages (no secrets).
- `switch_account`: Triggers `Antigravity Switcher.exe --switch <id> --from-plugin` as a detached process so the standalone app always prompts the user for confirmation (even when Antigravity is closed), safely closes Antigravity if running, swaps DPAPI credentials, and relaunches the chosen profile. Always confirm with the user before calling `switch_account`.
