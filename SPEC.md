# SvitloBar — Project Specification

## 1. Overview
**SvitloBar** is a lightweight Windows 11 background utility built with .NET 10 and WPF that monitors power outage schedules across Ukrainian regions, displays real-time status in the system tray/taskbar, and provides a modern Windows 11 flyout widget.

## 2. Data Source & Caching
- **Primary JSON Feed:** `https://raw.githubusercontent.com/chaichuk/UA-power-outages-monitor/main/artifacts/last-message.json`
- **Supported Regions:** All regions available in the feed (including Lviv Oblast `lvivska-oblast`, Ternopil Oblast `ternopilska-oblast`, etc.) with subgroup selection (`1.1` – `6.2`), normalizing region-specific slot states into unified statuses.
- **Polling & Offline Resilience:**
  - Automatic background refresh every **10 minutes** + manual refresh button in the flyout.
  - Persist the latest valid JSON response and user settings to `%LocalAppData%\SvitloBar\` so countdowns and timelines continue working offline during power outages.

## 3. Taskbar Integration (Two-Stage Architecture)
Abstract taskbar UI behind `IStatusHost`:
- **Stage 1 (MVP — `TrayIconHost`):** Dynamic system tray icon (`NotifyIcon`) changing color/badge based on current state:
  - Green: Power ON (`+`)
  - Red: Scheduled Outage (`-`)
  - Yellow: Possible Power / Transitional (`~`)
  - Gray/Orange: Emergency Outage or Unknown (`?`)
  - Rich hover tooltip showing current status and countdown.
- **Stage 2 (Upgrade — `TaskbarWidgetHost`):** Custom borderless WinAPI widget positioned on the Windows 11 taskbar to the left of the tray chevron (`^`), displaying live status + countdown text and opening the flyout on hover/click.

## 4. Flyout Window UI & UX
- **Appearance:** Borderless dark-translucent rounded window (`CornerRadius="16"`) with Windows 11 Acrylic backdrop (`DwmSetWindowAttribute`), positioned in the bottom-right corner above the taskbar. Supports "Pin" (keep open) and auto-close on focus loss.
- **Primary Location Card (Top):**
  - Region name, subgroup badge, live status indicator, and last updated timestamp.
  - Large countdown/interval display (e.g., `19:00 – 21:00` and `Через 1 год 20 хв`).
  - **24-Hour Timeline Bar (Today):** 48 half-hour segments colored Green/Red/Yellow, a crisp white vertical marker for current time, hour labels every 3 hours (`00`, `03`, `06`... `24`), and an **interactive hover tooltip** showing exact interval times when hovering over any segment.
  - **Tomorrow Timeline Bar:** Displayed directly below Today's timeline whenever `date_tomorrow` data is published in the feed; completely hidden (`Collapsed`) without any placeholder text when unpublished.
- **Multi-Location Support:**
  - Users can save multiple profiles (e.g., "Дім — Львів 1.1", "Друг — Тернопіль 2.2").
  - One profile is marked as **Primary** (shown in full detail).
  - Additional pinned profiles are rendered below as **compact single-row cards** (Location + Group, Status dot, Next event time, and a slim 4px mini-timeline). Clicking a compact card swaps/expands it for inspection, with a quick collapse/expand toggle to hide secondary cards when only the primary view is needed.

## 5. Notifications & System Integration
- **Alerts:** Windows Toast notifications + custom `.wav`/`.mp3` sound alerts for:
  1. Upcoming outage warning (configurable: 15 or 30 minutes before).
  2. Schedule changes affecting the **selected group(s)** specifically (ignoring updates to unrelated groups).
  - Independent toggles in Settings to enable/disable outage reminders, schedule change alerts, and sounds (no quiet hours needed).
- **Autostart:** Enabled by default on first run; controlled via a toggle in Settings that manages `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (appears natively in Windows Task Manager Startup apps without requiring admin rights or code signing).
- **Build & Distribution:** Configure `.csproj` for clean **Single-File Publish** (`SvitloBar.exe`) for GitHub Releases, plus English `README.md` and Ukrainian `README.uk.md`.
