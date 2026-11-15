![CenterStage — Find your center. Automatic window centering for Windows.](assets/readme-header.png)

# CenterStage

CenterStage is a Windows tray utility for centering eligible new windows and manually centering the foreground window with a configurable modifier shortcut. Release downloads will be published after release validation.

## Current behavior

- Automatic centering watches new window lifetimes, waits for stable geometry and avoids replaying windows already present at startup.
- Manual centering defaults to three separate Shift taps within one second. General Settings can choose Control, 2–5 taps and a 200–2000 ms window. Repeats, overlapping modifiers, chords and long holds do not count as separate taps.
- Centering uses the target window's monitor working area and preserves size. Oversized targets keep their top-left visible.
- Shell surfaces, hidden/cloaked, child, minimized/maximized/full-screen and application-owned settings windows are conservatively excluded. Per-app rules and explicit exclusions further restrict eligibility. Ordinary File Explorer windows are eligible.
- The tray's **Enabled** switch controls manual and automatic centering. General Settings can pause automatic centering while leaving manual centering available.
- **Minimize to tray** in General controls whether minimizing hides the window in the tray or leaves it on the taskbar. **Close to tray** closes the settings window while centering continues. Double-click the tray icon or choose **Open Settings** to reopen it; choose **Exit** to stop the app. Windows may place the tray icon in its hidden-icons overflow.
- **Launch on startup** starts the app in the tray at sign-in. Manually opening CenterStage shows its window, including when it is already running. There is no separate open-window-on-startup switch.
- The main window stays at 720 × 560 display-scaled units. Its minimum and maximum sizes match; resizing and maximizing are disabled. Minimize and Close remain available.
- Exclusions accept executable names such as chrome.exe. Enter adds, Delete removes a selected entry, and search filters the list. Changes save immediately; errors remain visible.
- **Diagnostics**, the last navigation item, contains Logs, Statistics and Logging tabs. Statistics retain confirmed moves, successful per-app counts, response time, local-day/week/month activity, reset and CSV export. Skips/cancellations do not become failures.
- Logs preview the latest 200 matching entries, keeping multiline records together. Short logs let the surrounding page scroll; longer contents scroll inside the bounded log section. **Open File** opens the complete log.
- Light, Dark and System appearance are available. Windows high contrast overrides colors while active and preserves the saved preference.
- Notifications and logging are optional. File logging can be switched in **Diagnostics → Logging** or the tray and takes effect immediately. Console logging and verbosity are also under Diagnostics; console changes require restart.
- The monochrome bracket icon appears in the app, title bar and About page. The tray uses a white bracket when enabled and a gray bracket when disabled.

OS restrictions vary by application. Compatibility with every third-party window, mixed-DPI hardware setup or elevated target is not guaranteed.

## Availability and requirements

CenterStage is in development. There is currently no release download or installer.
The current application targets Windows x64 and uses WPF/Windows Forms. Building
from source requires the stable .NET 10 SDK selected by [global.json](global.json).
Compatibility with a particular Windows version or third-party application should
be checked before relying on automatic centering.

## Build and test from source

Use Windows and the stable .NET 10 SDK selected by [global.json](global.json). Core depends on WindowsDesktop/WPF/WinForms; it is not a portable headless library.

Run these commands in your own development checkout. Project maintainers use the
separate private development repository; the maintained CenterStage publication
mirror receives verified source copies and is never used for development or builds.

```powershell
dotnet restore CenterStage.sln
dotnet build CenterStage.sln --no-restore
dotnet test CenterStage.sln --no-restore --verbosity minimal
```

The development executable is CenterStage.WPF/bin/Debug/net10.0-windows/win-x64/CenterStage.exe. Keep the complete output folder together for manual use. Starting the normal executable installs hooks and can move eligible windows. Tests use temporary storage, fake boundaries and owned nonactivating windows/processes.

The startup preference is enabled by default. Normal application startup applies it through the current-user Run entry with the background-start argument; disable it in General Settings when unwanted.

## Local data

| Data | Default location |
|---|---|
| Settings | %APPDATA%/CenterStage/settings.json |
| Statistics | %APPDATA%/CenterStage/statistics.json |
| Optional diagnostic files | %APPDATA%/CenterStage/debug_*.log |

Settings/statistics retain recoverable backups and expose persistence errors. Direct JSON edits take effect after restart. Advanced per-app/sensitivity fields exist in the schema; the current UI does not edit every field.

Diagnostic files use a bounded worker queue and rotate at approximately 1 MiB with five retained files by default. Drops/errors are exposed. The viewer reads a bounded tail off the UI thread. Executable names can appear locally in statistics/diagnostics; raw key events and window titles are not recorded.

## Architecture and verification

| Project | Responsibility |
|---|---|
| CenterStage.Core | Windows/native policy, geometry, observation, bounded centering, settings/statistics, hotkeys and lifecycle |
| CenterStage.WPF | Navigation/settings, tray, themes, accessible activity bars, icons and log viewer |
| CenterStage.Core.Tests / CenterStage.WPF.Tests | Isolated services, concurrency, native fixtures and actual WPF surfaces |
| CenterStage.NativeTestHost | Build-only foreign-process placement and mutex fixtures |

Release builds use generic compiler source paths and omit debugging-symbol files. Keep local Debug builds, user data and diagnostic logs out of published artifacts.

No representative hardware benchmark has been completed. Real keyboard-hook delivery/removal, Narrator, OS preference notifications, custom contrast palettes, hardware monitor changes and broad third-party behavior still need manual validation.

## Reporting problems

Use [GitHub Issues](https://github.com/samonjoat/CenterStage/issues) when you have
access to the repository. Include the app version from About, your Windows
version, the affected application and steps to reproduce the problem. Check
diagnostic files before sharing them: executable names, file paths and other
local details may reveal private information. Share only the relevant, sanitized
excerpt.

## License and credits

CenterStage's original code is licensed under the [MIT License](LICENSE).
Copyright (c) 2026 Samon Joat. The app credit remains **SJ**.

Third-party libraries, fonts and tools retain their own licenses and credits;
see [third-party notices](THIRD-PARTY-NOTICES.txt). Include the applicable license
and notices when redistributing the app or its dependencies.
