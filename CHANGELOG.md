# Changelog

All notable changes to **SvitloBar** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.2] - 2026-12-20

### Changed
- Routine update checks now read the public GitHub Releases redirect instead of consuming anonymous REST API quota.
- Release builds now publish a versioned update manifest (`SvitloBar-update-vX.Y.Z.json`) containing file sizes and SHA-256 digests for both executables, while keeping the GitHub REST API as a fallback.

### Improved
- Settings now explains update check failures and displays the GitHub rate-limit reset time when available, retrying automatically once the window resets.

## [1.0.1] - 2026-12-19

### Added
- **In-app GitHub Releases updater:** checks for new stable releases after startup and daily thereafter (configurable in **Settings → Updates**), verifies file size and SHA-256 checksum over HTTPS, and supports both per-user installer upgrades and portable self-replacement with rollback.
- **Optional global keyboard shortcut:** configurable under **Settings → System** (disabled by default) with conflict detection that preserves the previous shortcut if Windows rejects a combination.

### Improved
- **Faster first flyout open:** prewarms the flyout window during application idle (~6 seconds after launch) and reuses unchanged timeline segments and compact cards on live ticks.
- **Taskbar widget reliability:** retries taskbar integration after sleep/resume and redraws cleanly after display or DPI changes.

### Fixed
- Restored the original UI culture after coordinator unit tests so English CI hosts do not affect subsequent Ukrainian assertions.

## [1.0.0] - 2026-12-12

### Added
- Initial stable release of **SvitloBar** for Windows 10 (2004+) and Windows 11.
- **Fluent Acrylic flyout** with live **System / Light / Dark** themes, **Ukrainian & English** localization, Pin mode, and automatic dismiss on focus loss.
- **First-run onboarding window** to select language, theme, primary region and queue, autostart, and taskbar host mode.
- **Interactive 24-hour timelines** (48 half-hour slots, Kyiv current-time marker, 3-hour scale ticks, contiguous interval tooltips, automatic Tomorrow timeline once published).
- **Multi-location & multi-queue profiles** with collapsible compact secondary cards, mini-timelines, one-click focus swap, and reordering.
- **System Tray icon** (default) and **experimental native Win32 Windows 11 Taskbar Widget** with live switching and automatic fallback to tray.
- **Native Windows Toast & sound notifications:** configurable 1–120 minute upcoming outage warnings, schedule change and emergency outage alerts, built-in chime or custom `.wav` / `.mp3` files.
- **Offline resilience:** 5-minute `ETag` polling with atomic local caching under `%LocalAppData%\SvitloBar\`.
- **Distribution:** per-user Inno Setup 6 installer (no admin rights required) and self-contained single-file portable executable.

[1.0.2]: https://github.com/viktor-ishchyshyn/SvitloBar/compare/v1.0.1...v1.0.2
[1.0.1]: https://github.com/viktor-ishchyshyn/SvitloBar/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/viktor-ishchyshyn/SvitloBar/releases/tag/v1.0.0
