# SvitloBar

[![CI](https://github.com/viktor-ishchyshyn/SvitloBar/actions/workflows/ci.yml/badge.svg)](https://github.com/viktor-ishchyshyn/SvitloBar/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/viktor-ishchyshyn/SvitloBar?label=release)](https://github.com/viktor-ishchyshyn/SvitloBar/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)
[![Windows 10 / 11](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4)](https://www.microsoft.com/windows)

**English** | [Українська](README.uk.md) | [Changelog](CHANGELOG.md)

**SvitloBar** is a lightweight, native Windows 10/11 desktop utility built with **.NET 10** and **WPF** that tracks power outage schedules across Ukrainian regions, displays real-time power status in the system tray or directly on the Windows 11 taskbar, and opens a modern Fluent Acrylic flyout with interactive 24-hour timelines.

---

## Screenshots

| Flyout (English) | Settings |
| :---: | :---: |
| ![SvitloBar Flyout](docs/screenshots/flyout-en.png) | ![SvitloBar Settings](docs/screenshots/settings.png) |

**Taskbar Widget (Windows 11, experimental):**

![SvitloBar Taskbar Widget](docs/screenshots/taskbar-widget.png)

---

## Features

- **Windows 11 Fluent UI (System / Light / Dark):** Borderless Acrylic flyout (`DwmSetWindowAttribute`), native rounded corners, live System/Light/Dark theme switching, a **Pin** toggle, and automatic dismiss on focus loss.
- **Bilingual Interface (Ukrainian & English):** Automatically detects Windows display language on first launch and switches live between Ukrainian and English in Settings without restarting.
- **First-Run Onboarding:** Compact setup window on initial launch to pick language, theme, primary region/queue, startup preference, and Windows 11 taskbar mode.
- **Interactive 24-Hour Timelines:** 48 half-hour segments (green = power ON, red = scheduled outage, yellow = possible power, gray = unknown), exact Kyiv current-time marker, 3-hour scale ticks, and contiguous interval hover tooltips. Tomorrow's timeline appears automatically once published.
- **Multi-Location & Multi-Queue Profiles:** Track one or many schedules simultaneously — across different regions or multiple queues within the same region — with collapsible compact secondary cards, mini-timelines, one-click focus swap, and drag-free ordering.
- **System Tray & Experimental Windows 11 Taskbar Widget:**
  - **System Tray (Default):** Crisp colored lightning icon with live countdown tooltip and a custom Fluent WPF context menu.
  - **Taskbar Widget (Experimental, Windows 11):** Pure native Win32 child layered window embedded in the taskbar with DPI/theme sync, sibling widget collision avoidance, optional hover-to-open flyout, and automatic fallback to tray.
- **Global shortcut.** Under Settings → System, choose modifiers and a letter (for example, `Ctrl + Alt + S`) to toggle the flyout. This option starts off. If Windows rejects a combination, the previous shortcut remains active. Windows cannot detect shortcuts handled locally by other apps.
- **Native Windows 11 Toast & Sound Alerts:**
  - Configurable upcoming outage warnings (**1–120 minutes** ahead) with deduplication.
  - Schedule change and emergency outage notifications scoped to either your **primary location** or **all saved locations**.
  - Independent toggles for outage warnings, schedule changes, and alert sounds, with a built-in chime or custom `.wav` / `.mp3` files.
- **Offline Resilience:** Polls the upstream feed every 5 minutes using `ETag` conditional requests and caches validated schedules atomically under `%LocalAppData%\SvitloBar\`, so countdowns and timelines continue working during power and internet outages.
- **Zero-Elevation Setup & Autostart:** Per-user installation (`%LocalAppData%\Programs\SvitloBar`) and `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` autostart with no administrator rights required.

---

## Requirements

- **OS:** Windows 10 2004+ (build `19041+`, x64) or Windows 11 (x64). Native Acrylic backdrop, rounded corners, and the experimental Taskbar Widget require Windows 11; Windows 10 uses System Tray mode with an automatic translucent fallback surface.
- **Runtime:** None required for the Installer or Portable release (self-contained). Building from source requires the **.NET 10 SDK**.

---

## Installation & Running

> [!NOTE]
> **Windows SmartScreen:** Prebuilt releases are not signed with a paid EV code-signing certificate, so Windows Defender SmartScreen may show a *"Windows protected your PC"* warning on first launch. Click **More info → Run anyway** to proceed. Every release includes SHA-256 checksums (`SvitloBar-update-vX.Y.Z.json` and GitHub release asset digests), or you can build directly from source below.

### Option 1: Windows Installer — Recommended ([GitHub Releases](https://github.com/viktor-ishchyshyn/SvitloBar/releases/latest))
1. Download `SvitloBar-Setup-vX.Y.Z.exe` from the latest GitHub Release.
2. Run the installer (no administrator rights required — installs per-user into `%LocalAppData%\Programs\SvitloBar`, adds a Start Menu shortcut, and supports clean in-place upgrades and uninstallation).
3. On first launch, choose your language, theme, region, queue, and startup preference in the onboarding window.

### Option 2: Portable Single-File Executable ([GitHub Releases](https://github.com/viktor-ishchyshyn/SvitloBar/releases/latest))
1. Download `SvitloBar-Portable-vX.Y.Z.exe` from the latest GitHub Release.
2. Place it in any folder (for example `C:\Tools\SvitloBar\`) and double-click it — no installation or `.NET` runtime required.
3. Click the lightning icon in the Windows system tray to open the flyout, or right-click it → **Settings** to manage your locations and alerts.

### Option 3: Build & Run from Source

```powershell
# Clone the repository
git clone https://github.com/viktor-ishchyshyn/SvitloBar.git
cd SvitloBar

# Build and run tests
dotnet build SvitloBar.sln -warnaserror
dotnet test SvitloBar.sln

# Run in development mode
dotnet run --project SvitloBar\SvitloBar.csproj
```

---

## Updates

SvitloBar checks [GitHub Releases](https://github.com/viktor-ishchyshyn/SvitloBar/releases/latest) one minute after startup and daily while running. You can disable automatic checks or check manually in **Settings → Updates**. When a newer stable release is available, a link appears in the flyout (see [CHANGELOG.md](CHANGELOG.md) for version history).

Update checks read the public latest-release redirect and fetch file sizes and SHA-256 checksums from the matching JSON release asset, with the GitHub REST API as a fallback. Choose **Download update** and confirm the restart after verification. SvitloBar checks the exact asset name, size, and SHA-256 digest over HTTPS (this relies on the repository and GitHub account remaining secure and does not independently authenticate a publisher signature).

- Installed copies use the per-user installer and restart on success.
- Portable copies keep the same filename and save the previous version in `.svitlobar-updates` next to the executable. The folder must be writable and support Windows Internet-zone metadata. If Windows blocks the launch, SvitloBar attempts to restore the original file.
- If a download fails, you are upgrading from `v1.0.0`, or you run a development build, download the latest release manually from **GitHub Releases**.

## Building Release Artifacts (Portable + Installer)

To run all unit tests, publish the standalone `win-x64` single-file executable, and compile the Inno Setup 6 installer in one command:

```powershell
.\scripts\build-release.ps1
```

To distribute a new version, set `Version` in `SvitloBar/SvitloBar.csproj` to a higher `major.minor.patch` value and run the script. Create a GitHub release for the matching `vX.Y.Z` tag, attach both EXEs and `SvitloBar-update-vX.Y.Z.json` without renaming them, then publish it as the latest stable release. The script builds locally and never pushes tags or uploads binaries.

The script writes three files to `release/`
- `release\SvitloBar-update-v1.0.2.json` — EXE sizes and SHA-256 digests
- `release\SvitloBar-Setup-v1.0.2.exe` — Inno Setup 6 per-user installer (Ukrainian & English)
- `release\SvitloBar-Portable-v1.0.2.exe` — self-contained single-file portable executable

To build only the raw single-file executable without Inno Setup:

```powershell
dotnet publish SvitloBar\SvitloBar.csproj -c Release -r win-x64 /p:PublishProfile=WinX64SingleFile
```

---

## Data Storage, Source & License

- **Local settings & offline cache:** `%LocalAppData%\SvitloBar\` (`settings.json`, `last-feed.json`, `last-feed.meta.json`).
- **Schedule Data Source:** Powered by [chaichuk/UA-power-outages-monitor](https://github.com/chaichuk/UA-power-outages-monitor) (`artifacts/last-message.json`).
- **License:** Distributed under the [MIT License](LICENSE).
