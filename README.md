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
- **Offline Resilience:** Polls the upstream feed every 10 minutes using `ETag` conditional requests and caches the latest schedule atomically under `%LocalAppData%\SvitloBar\`, so countdowns and timelines continue working during power and internet outages.
- **Zero-Elevation Autostart:** Registers cleanly under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` on first run and can be toggled anytime in Settings.

---

## Requirements

- **OS:** Windows 11 (x64) — also works on Windows 10 2004+ (build `19041+`) with an automatic translucent dark fallback surface.
- **Runtime:** None required for the standalone Single-File `SvitloBar.exe` release (self-contained). Building from source requires the **.NET 10 SDK**.

---

## Installation & Running

### Option 1: Standalone Executable (GitHub Releases)
1. Download `SvitloBar.exe` from the latest GitHub Release.
2. Place it in any folder (for example `C:\Tools\SvitloBar\`) and double-click `SvitloBar.exe`.
3. Click the lightning icon in the Windows system tray to open the flyout, or right-click it → **Налаштування** to select your region(s) and queue(s).

### Option 2: Build & Run from Source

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

## Single-File Publish

To build a standalone, self-contained `SvitloBar.exe` (`win-x64`) with embedded icon and alert chime:

```powershell
dotnet publish SvitloBar\SvitloBar.csproj -c Release -r win-x64 /p:PublishProfile=WinX64SingleFile
```

The single-file executable is written to:
`SvitloBar\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish\SvitloBar.exe`

---

## Data Storage & Source

- **Local settings & offline cache:** `%LocalAppData%\SvitloBar\` (`settings.json`, `last-feed.json`, `last-feed.meta.json`).
- **Schedule Data Source:** Powered by [chaichuk/UA-power-outages-monitor](https://github.com/chaichuk/UA-power-outages-monitor) (`artifacts/last-message.json`).
