# SvitloBar

**English** | [Українська](README.uk.md)

**SvitloBar** is a lightweight, native Windows 11 desktop utility built with **.NET 10** and **WPF** that tracks power outage schedules across Ukrainian regions, shows real-time power status in the system tray, and opens a modern Windows 11 Acrylic flyout with interactive 24-hour timelines.

---

## Features

- **Windows 11 Fluent Dark UI:** Borderless Acrylic flyout (`DwmSetWindowAttribute`) positioned cleanly above the taskbar, matching native Windows 11 dark menus and rounded corners, with a **Pin** toggle and auto-close on focus loss.
- **Interactive 24-Hour Timelines:** 48 half-hour segments (green = power ON, red = scheduled outage, yellow = possible power, gray = unknown), exact Kyiv current-time marker, 3-hour scale ticks, and contiguous interval hover tooltips. Tomorrow's timeline appears automatically once published and stays cleanly hidden otherwise.
- **Multi-Location & Multi-Queue Profiles:** Monitor one or many schedules simultaneously — across different regions or multiple queues within the same region (e.g., two different queues in Lviv Oblast). Secondary locations appear as collapsible compact cards with 4px mini-timelines and swap into focus on click.
- **Dynamic System Tray & Dark Context Menu:** Anti-aliased colored lightning tray icon with live countdown tooltip and a custom Windows 11 Fluent Dark WPF context menu.
- **Native Windows 11 Toast & Sound Alerts:**
  - Upcoming scheduled outage warnings (**15** or **30 minutes** ahead) with automatic deduplication.
  - Schedule change notifications strictly scoped to your saved location profiles (ignoring updates in unrelated groups).
  - Independent toggles for outage warnings, schedule changes, and alert sounds, with built-in default chime or custom `.wav` / `.mp3` files.
- **Offline Resilience:** Polls the upstream feed every 5 minutes using `ETag` conditional requests and caches the latest schedule atomically under `%LocalAppData%\SvitloBar\`, so countdowns and timelines continue working during power and internet outages.
- **Zero-Elevation Autostart:** Registers cleanly under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` on first run and can be toggled anytime in Settings.

---

## Requirements

- **OS:** Windows 11 (x64) — also works on Windows 10 2004+ (build `19041+`) with an automatic translucent dark fallback surface.
- **Runtime:** None required for the standalone Single-File `SvitloBar.exe` release (self-contained). Building from source requires the **.NET 10 SDK**.

---

## Installation & Running

### Option 1: Windows Installer — Recommended (GitHub Releases)
1. Download `SvitloBar-Setup-vX.Y.Z.exe` from the latest GitHub Release.
2. Run the installer (no administrator rights required — installs per-user into `%LocalAppData%\Programs\SvitloBar`, adds a Start Menu shortcut, and supports clean in-place upgrades and uninstallation).
3. On first launch, the onboarding window lets you pick your language, theme, region, queue, and startup preference.

### Option 2: Portable Single-File Executable (GitHub Releases)
1. Download `SvitloBar-Portable-vX.Y.Z.exe` from the latest GitHub Release.
2. Place it in any folder (for example `C:\Tools\SvitloBar\`) and double-click it — no installation or `.NET` runtime required.
3. Click the lightning icon in the Windows system tray to open the flyout, or right-click it → **Settings** to manage your regions and queues.

### Option 3: Build & Run from Source

```powershell
# Clone the repository
git clone https://github.com/<your-username>/SvitloBar.git
cd SvitloBar

# Build and run tests
dotnet build SvitloBar.sln -warnaserror
dotnet test SvitloBar.sln

# Run in development mode
dotnet run --project SvitloBar\SvitloBar.csproj
```

---

## Building Release Artifacts (Portable + Installer)

To run all unit tests, publish the standalone `win-x64` single-file executable, and compile the Inno Setup 6 installer in one command:

```powershell
.\scripts\build-release.ps1 -Version 1.0.0
```

Both release artifacts are written to `release/`:
- `release\SvitloBar-Setup-v1.0.0.exe` — Inno Setup 6 per-user installer (Ukrainian & English)
- `release\SvitloBar-Portable-v1.0.0.exe` — self-contained single-file portable executable

To build only the raw single-file executable without Inno Setup:

```powershell
dotnet publish SvitloBar\SvitloBar.csproj -c Release -r win-x64 /p:PublishProfile=WinX64SingleFile
```

---

## Data Storage & Source

- **Local settings & offline cache:** `%LocalAppData%\SvitloBar\` (`settings.json`, `last-feed.json`, `last-feed.meta.json`).
- **Schedule Data Source:** Powered by [chaichuk/UA-power-outages-monitor](https://github.com/chaichuk/UA-power-outages-monitor) (`artifacts/last-message.json`).
