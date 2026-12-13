![CenterStage — Find your center.](assets/readme-header.png)

# CenterStage

**Find your center.**

Center new windows automatically, or bring the window you're using to the center
with three taps of Shift. Choose which apps to leave alone, set your shortcut,
and let CenterStage work from the Windows tray.

**Windows x64 · Free and open source · [MIT](LICENSE)**

[Download](#download) · [How it works](#how-it-works) · [Build from source](#build-from-source) · [Report a problem](https://github.com/samonjoat/CenterStage/issues)

https://github.com/user-attachments/assets/c6b57ec1-61a6-45a9-90f5-12d130bbb18a

![CenterStage General tab in Dark mode, showing the Active switch, automatic centering and other behavior settings, and the three-tap Shift shortcut.](assets/screenshots/settings-dark.png)

## Download

Get the latest Windows x64 build from [GitHub Releases](https://github.com/samonjoat/CenterStage/releases/latest):

- **Installer (`CenterStage-Setup-v1.0.0.exe`):** Installs CenterStage for Windows x64 with Start Menu shortcuts and an uninstaller. Self-contained — no separate .NET install required.
- **Portable ZIP (`CenterStage-v1.0.0-win-x64.zip`):** Extract the full folder anywhere and run `CenterStage.exe`. Keep the folder contents together.
- **Checksums (`SHA256SUMS.txt`):** Included with every release so you can verify your download.

> **Unsigned app:** CenterStage is free, open source, and is not code-signed with a paid certificate. Windows Defender SmartScreen may display *"Windows protected your PC"* when you run the installer or executable. If you choose to proceed, select **More info → Run anyway**, and verify the file hash against `SHA256SUMS.txt` (or build from source below).

## Why CenterStage?

- **Skip the dragging.** Automatically bring supported new windows to the center
  of their monitor without changing their size.
- **Recenter on command.** Tap Shift three times to center the active window.
  Prefer Control, a different tap count, or a custom timeout (`300–2000 ms`)? Change the shortcut in General.
- **Leave chosen apps alone.** Pick from currently running apps or type an executable name in Exclusions.
  Changes save as you make them.
- **Keep it in the background.** Run from the tray, pause or resume centering from General or the tray,
  and choose whether to launch at sign-in.

Light, Dark and System appearance are available, with support for Windows high contrast.

## How it works

1. **Open CenterStage.** Review your preferences in General. Automatic centering
   is on by default.
2. **Open a new window.** CenterStage centers supported windows within the
   monitor's usable area and keeps their existing size.
3. **Bring a window back.** Focus it and tap Shift three separate times within
   one second. You can change the key, tap count and timing in General.

Use **Exclusions** for apps you want to leave alone. **Enable CenterStage** in General
(and **Enabled** in the tray menu) pauses both automatic and manual centering; the
**Automatically center new windows** switch in General lets you keep just the shortcut.

## A few things to know

<details>
<summary>Which windows can it center?</summary>

CenterStage centers independent application windows in the space Windows leaves
available around the taskbar on each monitor. Both automatic centering and the
shortcut skip minimized, maximized and full-screen windows, desktop/system
surfaces, and transient popup menus. Embedded windows and dialogs
owned by another window, such as an editor's Save As dialog, stay in place.
A second independent document window can still be centered.
Automatic centering leaves windows that were already open at startup and
CenterStage's own settings window in place; you can still center them with the shortcut.
Oversized windows keep their size and their top-left corner visible.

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
The app uses WPF/Windows Forms. In your own checkout:

```powershell
dotnet restore CenterStage.sln
dotnet build CenterStage.sln --no-restore
dotnet test CenterStage.sln --no-restore --verbosity minimal
```

Open `CenterStage.WPF/bin/Debug/net10.0-windows/win-x64/CenterStage.exe` after
building. Keep the complete output folder together. Starting the app enables
its centering behavior without modifying your Windows startup entry unless you
turn on **Launch on startup** in General.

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
