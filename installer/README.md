# CenterStage installer

The Inno Setup script packages the reviewed self-contained Windows x64 application (`CenterStage.exe` and its runtime files) with Start Menu shortcuts and an optional desktop shortcut. CenterStage requires no account. Users who want the app to open when they sign in to Windows can turn on **Launch on startup** in General.

The installer uses a machine-wide installation folder (`Program Files\CenterStage`) and requests elevation to install there. Setup uses file-scoped Restart Manager handling. Uninstall checks whether the installed executable is still running and asks the user to close it from the tray menu first.

CenterStage releases are unsigned and licensed under MIT. To build an installer, supply the reviewed .NET 10 Windows x64 publish folder as `ReviewedPublishDir`, its recorded `CenterStage.exe` SHA-256 digest as `ReviewedExeSha256`, and optionally `MyAppReleaseVersion` (for example `1.0.0`) for the output filename. The script verifies the executable digest before packaging. Clean-VM install/uninstall verification remains a separate check on a disposable Windows host.
