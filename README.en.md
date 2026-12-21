<div align="center">
  <img src="assets/app-icon-preview.png" alt="Antigravity Switcher" width="96" />

  <h1>Antigravity Switcher</h1>

  <p>
    <strong>Native Windows desktop app for fast, safe switching between multiple Google Antigravity accounts</strong><br/>
    Keeps your chat history, workspaces, plugins, and settings shared (<code>.gemini</code>)
  </p>

  <p>
    <a href="README.md">فارسی</a> •
    <a href="README.en.md"><b>English</b></a>
  </p>

  <p>
    <a href="https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/latest">
      <img src="https://img.shields.io/badge/Release-v1.16.2-2563EB?style=flat-square" alt="Release" />
    </a>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11-0891B2?style=flat-square" alt="Windows" />
    <img src="https://img.shields.io/badge/.NET%20Framework-4.0%2B-047857?style=flat-square" alt=".NET Framework" />
    <img src="https://img.shields.io/badge/License-MIT-475569?style=flat-square" alt="MIT License" />
  </p>
</div>

---

## Overview

**Antigravity Switcher** is a lightweight, standalone Windows desktop utility (C# WinForms compiled with Windows' built-in `.NET Framework 4.0.30319 csc.exe`) that lets you manage and switch between multiple personal **Google Antigravity** accounts — with **zero modifications** to `app.asar` or `language_server.exe`.

---

## Key Features

| Feature | Details |
| :--- | :--- |
| **Native Single-File App** | Lightweight Windows app with no web UI or Node.js dependency; bundles the **Vazirmatn** font |
| **DPAPI-Protected Credential Switching** | Atomically saves and restores `gemini:antigravity` & `gemini:antigravity-unified` in Windows Credential Manager encrypted with `DataProtectionScope.CurrentUser` |
| **Shared Chats & Workspaces** | Each account uses an isolated `--user-data-dir` under `%LOCALAPPDATA%\AntigravitySwitcher\profiles\`, while `%USERPROFILE%\.gemini\` remains shared and untouched |
| **Cross-Process Lock & Rollback** | Acquires `switcher.agylock`, verifies `Antigravity.exe` & `language_server.exe` exit completely, and rolls back automatically on launch failure |
| **Quota & Base Models Sync** | Displays `5h` and `weekly` limits, reset countdowns, and base model names via `agy.exe`; if `agy.exe` fails (e.g. eligibility/country error) it automatically falls back to the local `language_server` RPC |
| **Per-Card & Sync-All Refresh** | Click `↻` on any card (even inactive ones without closing Antigravity) or **Sync All** at the bottom dock |
| **One-Click Add Account** | Creates a new isolated profile in one click and automatically picks up the Gmail address once you sign in inside Antigravity |
| **Bilingual & Multi-Theme** | **English** (default) and **فارسی (RTL)** + **Dark / Light / System** themes |
| **Privacy / Streamer Mode** | Masks Gmail addresses across cards, KPIs, and dialogs for safe screenshots and screen sharing |
| **Auto-Update with SHA-256 Verification** | Optional startup check with green/red header status light, in-app download verified against `SHA256SUMS.txt`, and safe silent upgrade or portable self-replace |
| **Optional Antigravity Plugin** | **Add to Antigravity** installs the global `account-switcher` plugin (only this optional plugin requires **Node.js**) |

---

## Installation

Download from [**GitHub Releases**](https://github.com/RahmanTabeshan/Antigravity-Switcher/releases/latest):

1. **Windows Installer (Recommended):** `Antigravity-Switcher-Setup-1.19.3.exe`
   - Per-user install to `%LOCALAPPDATA%\Programs\Antigravity Switcher\` (no Administrator prompt required)
   - Desktop & Start Menu shortcuts with the custom borderless icon
   - Optional checkbox during setup: **Add optional shortcut plugin inside Antigravity** (`mcp_config.json` is generated dynamically at install time)
   - Clean uninstaller in **Add/Remove Programs** (keeps saved account profiles intact)
2. **Portable Single-File Executable:** `Antigravity-Switcher-Portable-1.19.3.exe`

> Verify downloads against `SHA256SUMS.txt` attached to each release. Because this open-source binary is unsigned, Windows SmartScreen may show a warning — choose **More info → Run anyway** after verifying the checksum. See [CHANGELOG.md](CHANGELOG.md) for the full release history.

---

## Quick Start

### 1. Add a New Account
1. Open **Antigravity Switcher** and click **Add Account**.
2. Click **Switch & Sign In** in the confirmation dialog.
3. Sign in with your second Google account inside Antigravity. Your Gmail address appears automatically in the switcher.

<p align="center">
  <img src="docs/screenshots/main-en-dark.png" alt="Antigravity Switcher Main Dashboard — English Dark Mode" width="74%" />
</p>

### 2. Switch Between Accounts
- Click **Switch** on the target account card (or double-click the card).
- Confirm **Safe Restart Required**. The app will:
  1. Gracefully close `Antigravity.exe` and `language_server.exe`.
  2. Save the outgoing account's live credentials encrypted with **DPAPI** (`credentials.dpapi`).
  3. Restore the target account's vault and relaunch Antigravity with its isolated `--user-data-dir`.

<p align="center">
  <img src="docs/screenshots/modal-switch-fa.png" alt="Safe Restart Confirmation Modal" width="52%" />
</p>

### 3. Sync Quota & Available Models
- Primary source: the official **`agy` CLI** (`%LOCALAPPDATA%\agy\bin\agy.exe`).
- Click **`↻`** on any card to refresh just that account, or **Sync All** in the bottom dock.
- Click the model count chip (e.g., **`2 models`**) to open the detailed quota and models modal.
- **Automatic fallback:** if `agy.exe` fails (e.g. `Eligibility check failed` / unsupported country), the same quota is read from the local `language_server` RPC (`RetrieveUserQuotaSummary` with `forceRefresh`):
  - Active profile: queried from the running `language_server` when Antigravity is running with that same profile (no closing or credential swap). If Antigravity is closed or running with a different profile, an isolated temporary `language_server` is started with the active account's live credentials (no swap when nothing else is running; the active profile's saved vault is swapped in temporarily and restored when another profile is running).
  - Running Antigravity with another profile directory but the same account: if Antigravity runs on a different data directory (e.g. started from the Start menu on the `default` profile) yet is signed in with the **same e-mail as the target account** (read from the non-secret `agy.onboarding.lastLoginUsername` key of that directory's `app_storage.json`), the live session belongs to the target account: quota is read directly from the running `language_server`, no vault is required, and the live session is saved into that profile's vault after success. For an inactive target signed in this way, the temporary `language_server` uses the live credentials directly (no swap).
  - Inactive profile: the profile's saved session is briefly applied from the DPAPI vault and an isolated temporary `language_server` is started, queried, then killed and the active session is restored (using the same QuotaSwap recovery journal).
  - The model list is preserved from the profile's previous cached snapshot in this mode.

<p align="center">
  <img src="docs/screenshots/modal-quota-en.png" alt="Quota and Available Models Details" width="52%" />
</p>

### 4. Optional In-App Antigravity Shortcut
- Requirement for this optional plugin only: **Node.js** available on `PATH` (the standalone desktop app itself has zero Node.js dependency).
- Click **Add to Antigravity** in the bottom dock and restart Antigravity once.
- **Account Switcher** appears in the sidebar and reads live data from `%LOCALAPPDATA%\AntigravitySwitcher\profiles.json` — new accounts appear automatically without reinstalling the plugin.
- Language switching (**English / فارسی**) is also available directly inside the plugin panel.

<p align="center">
  <img src="docs/screenshots/plugin-panel-en.png" alt="Account Switcher plugin panel inside Antigravity" width="84%" />
</p>

### 5. Language, Theme & Privacy Mode
- Switch live between **English** (default) and **فارسی (RTL)**, and choose **Dark / Light / System** theme from the top header.
- Toggle Privacy Mode to mask Gmail addresses across cards and dialogs for screenshots or screen sharing.

<p align="center">
  <img src="docs/screenshots/main-fa-dark.png" alt="Persian RTL — Dark Mode" width="49%" />
  <img src="docs/screenshots/main-fa-light.png" alt="Persian RTL — Light Mode" width="49%" />
</p>

---

## Architecture & Security

```text
%LOCALAPPDATA%\AntigravitySwitcher\          # Kept outside Git
├── profiles.json                            # Profile metadata, theme, language & cached quota
├── profiles.json.bak                        # Atomic backup for automatic recovery
├── switcher.agylock                         # Cross-process exclusive lock file
├── switch.log                               # Non-secret step/PID diagnostic log
└── profiles\
    ├── default\credentials.dpapi (+ .bak)   # DPAPI-encrypted session snapshot
    └── <profile-id>\                        # Isolated --user-data-dir + credentials.dpapi

%USERPROFILE%\.gemini\                       # Shared & untouched across all accounts
├── antigravity\conversations\               # Conversation history
├── antigravity\brain\                       # Artifacts & session files
└── config\plugins\account-switcher\         # Optional official global plugin
```

- Credentials are read strictly in memory solely to persist/restore them locally encrypted with **Windows DPAPI** (`CurrentUser`) — never logged, exported, stored in plaintext, or committed to Git.
- Config and vault writes use atomic temp-file + `File.Replace` + `.bak` with automatic rollback on failure.
- During inactive quota sync (`QuotaSwap`), an encrypted recovery journal (`quotaswap.pending.dpapi`) ensures interrupted swaps automatically restore on the next run. (Note: if Antigravity refreshes its own token inside that brief window, a retry may be needed; also, signing out inside Antigravity intentionally does not wipe the prior saved vault so transient empty reads cannot cause data loss.)
- Never modifies `app.asar` or `language_server.exe`.

---

## CLI Reference

| Flag | Description |
| :--- | :--- |
| `--version` / `-v` | Print app version |
| `--help` / `-h` | Print CLI usage help |
| `--list` | List saved profile IDs, display emails, and active state |
| `--status` | Show running Antigravity/LS counts, active profile, and live credential count |
| `--sync-quota [profile-id]` | Refresh quota and base models for one profile |
| `--sync-all` | Refresh quota and base models for all saved profiles |
| `--set-language <fa\|en>` | Update UI language safely under `switcher.agylock` |
| `--switch <profile-id> [--from-plugin]` | Safely switch to the specified profile (`--from-plugin` always confirms) |
| `--tray` | Start minimized in the System Tray |
| `--install-plugin` | Install the global `account-switcher` plugin |
| `--uninstall-plugin` | Remove the global `account-switcher` plugin |

---

## Build from Source

**Requirements:** Windows 10/11 (uses built-in `.NET Framework 4.0.30319 csc.exe` — no Visual Studio or Node.js required). **Inno Setup 6** is required only to build the Windows Installer.

```powershell
# Compile standalone single-file executable
powershell -ExecutionPolicy Bypass -File scripts/build.ps1

# Run automated tests (uses isolated temp directories, never live user data)
powershell -ExecutionPolicy Bypass -File tests/RunTests.ps1

# Build Installer (Setup.exe), Portable executable, and SHA256SUMS.txt
powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1 -Version 1.16.2

# (Optional) Regenerate assets/app.ico and preview PNG
powershell -ExecutionPolicy Bypass -File scripts/generate-icon.ps1
```

---

## FAQ

- **Will Antigravity updates delete the plugin or my accounts?**
  No. Profiles live in `%LOCALAPPDATA%\AntigravitySwitcher\` and the plugin lives in `%USERPROFILE%\.gemini\config\plugins\account-switcher\`, both outside `%LOCALAPPDATA%\Programs\Antigravity\`.
- **What if I move the portable `.exe` to a new folder?**
  Run it once from the new location and click **In Antigravity ✓** → **Update Shortcut** to update `launcher-config.json`.
- **Why does quota sync use `agy.exe`, and what is the fallback?**
  The primary source is the official read-only `agy.exe usage --json` and `agy.exe models`. If `agy.exe` fails (for example an eligibility/country error), the app automatically falls back to the local `language_server` RPC (`RetrieveUserQuotaSummary`), the same source Antigravity itself uses to display quota — against the running instance when it uses the active profile, otherwise a temporary isolated `language_server` (with the live credentials for the active profile, or the profile's stored session swapped in from the DPAPI vault for other profiles). No token is ever logged, printed, or stored in plaintext.

---

## License

[MIT](LICENSE) © 2026 Rahman Tabeshan
