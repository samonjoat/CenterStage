![CenterStage — Find your center.](assets/readme-header.png)

# CenterStage

**Find your center.**

Center new windows automatically, or bring the window you're using to the center
with three taps of Shift. Choose which apps to leave alone, set your shortcut,
and let CenterStage work from the Windows tray.

**Windows x64 · Free and open source · [MIT](LICENSE)**

[How it works](#how-it-works) · [Build from source](#build-from-source) · [Report a problem](https://github.com/samonjoat/CenterStage/issues)

> **In development.** A release download is not available yet.

![CenterStage settings in Dark mode, showing automatic centering and the three-tap Shift shortcut.](assets/screenshots/settings-dark.png)

## Why CenterStage?

- **Skip the dragging.** Automatically bring supported new windows to the center
  of their monitor without changing their size.
- **Recenter on command.** Tap Shift three times to center the active window.
  Prefer Control or a different tap count? Change the shortcut in General.
- **Leave chosen apps alone.** Exclude apps you prefer to position yourself.
  Changes save as you make them.
- **Keep it in the background.** Run from the tray, pause centering when you
  need to, and choose whether to launch at sign-in.

Light, Dark and System appearance are available, with support for Windows high contrast.

## How it works

1. **Open CenterStage.** Review your preferences in General. Automatic centering
   is on by default.
2. **Open a new window.** CenterStage centers supported windows within the
   monitor's usable area and keeps their existing size.
3. **Bring a window back.** Focus it and tap Shift three separate times within
   one second. You can change the key, tap count and timing in General.

Use **Exclusions** for apps you want to leave alone. The tray's **Enabled** switch
pauses both automatic and manual centering; the automatic-centering switch in
General lets you keep just the shortcut.

## A few things to know

<details>
<summary>Which windows can it center?</summary>

CenterStage centers independent application windows in the space Windows leaves
available around the taskbar on each monitor. Both automatic centering and the
shortcut skip minimized, maximized and full-screen windows, desktop/system
surfaces, and CenterStage's own settings window. Embedded windows and dialogs
owned by another window, such as an editor's Save As dialog, stay in place.
A second independent document window can still be centered.
Automatic centering leaves windows that were already open at startup in place;
you can still center them with the shortcut. Oversized windows keep their size
and their top-left corner visible.

Some applications, elevated windows and display setups may behave differently.
Compatibility with every window is not guaranteed.

</details>

<details>
<summary>How do I keep it running or stop it?</summary>

Close the settings window to keep centering active in the tray. Double-click its icon or choose
**Open Settings** to reopen the window; choose **Exit** to stop CenterStage.
Windows may put the icon in the tray's hidden-icons menu.

**Minimize to tray** and **Launch on startup** are controlled in General.
Enable Launch on startup to start this copy in the tray at sign-in. General can also help repair a registration left by another copy.
Opening the app manually shows its settings, even if it's already running.

</details>

<details>
<summary>Where are my settings and activity stored?</summary>

Data stays in local files under `%APPDATA%/CenterStage/`:

| File | Purpose |
|---|---|
| `settings.json` | Your preferences and exclusions |
| `statistics.json` | Centering activity |
| `statistics.json.reset` | Identifies the latest statistics reset across Windows sessions |
| `debug_*.log` | Optional diagnostic logs |

Statistics and CSV export are in **Diagnostics → Statistics**. Optional logging
is in **Diagnostics → Logging**. Settings and statistics keep recoverable backups.
Updated copies running in separate Windows sessions for the same account share preferences and activity. A window already at the center adds no new move to Statistics. Older totals are preserved. Restart the app after editing JSON files directly.

Executable names can appear in activity and diagnostic files. Raw keystrokes and
window titles are not recorded. Check files for private details before sharing them.

</details>

## Build from source

<details>
<summary>Windows and .NET development instructions</summary>

Use Windows x64 and the .NET 10 SDK selected by [global.json](global.json).
The app uses WPF/Windows Forms. In your own development checkout:

```powershell
dotnet restore CenterStage.sln
dotnet build CenterStage.sln --no-restore
dotnet test CenterStage.sln --no-restore --verbosity minimal
```

Open `CenterStage.WPF/bin/Debug/net10.0-windows/win-x64/CenterStage.exe` after
building. Keep the complete output folder together. Starting the app enables
its centering behavior and applies your startup preference.

Maintainer development and verification happen in a separate private development
checkout. The maintained CenterStage mirror receives reviewed source snapshots;
it is never used for development or builds.

</details>

## Found a problem?

[Open an issue](https://github.com/samonjoat/CenterStage/issues) with your Windows
version, the CenterStage version shown in About, the affected app and the steps
to reproduce it. If sharing logs, include only a relevant excerpt after removing
private file paths and other personal details.

## License

Created by **Samon Joat (SJ)**. CenterStage's original code is available under the
[MIT License](LICENSE). Dependencies retain their own terms and credits; see
[third-party notices](THIRD-PARTY-NOTICES.txt).
