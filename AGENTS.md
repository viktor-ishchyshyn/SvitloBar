# Agent Guidelines — SvitloBar

## Tech Stack & Architecture
- **Framework:** .NET 10 (`net10.0-windows`), C# 13, WPF.
- **UI Style:** Windows 11 Fluent aesthetic (borderless acrylic/dark translucent flyout, rounded corners, `Segoe UI Variable`). Prefer clean custom XAML styles or `WPF-UI` without bloated third-party dependencies.
- **Architecture:** Clean separation of concerns:
  - `Core/` — schedule models, time calculations, JSON parser, offline cache, diff detector.
  - `Services/` — background polling timer, Windows Toast & sound notifications, Windows Registry startup manager.
  - `Hosts/` — taskbar integration abstracted behind `IStatusHost` (`TrayIconHost` for Stage 1, `TaskbarWidgetHost` for Stage 2).
  - `UI/` — Flyout window, compact location cards, settings view.

## Coding & Localization Rules
- Write all code, identifiers, comments, XML docs, and git commit messages in **English**.
- Default UI strings must be in **Ukrainian**, structured cleanly (e.g., via `.resx` resource files) to allow adding English localization later.
- Keep commits atomic and logical by feature (ready for clean history).
- Always maintain `PLAN.md` (step-by-step roadmap) and `PROGRESS.md` (completed tasks, current state, next steps) in the project root.
