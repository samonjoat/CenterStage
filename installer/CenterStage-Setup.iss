; CenterStage Installer Script
; Inno Setup Script for CenterStage Window Centering Application
; https://jrsoftware.org/isinfo.php

#define MyAppName "CenterStage"
; Packaging must select a reviewed publish directory and its executable digest explicitly.
#ifndef ReviewedPublishDir
  #error Supply ReviewedPublishDir for the reviewed .NET 10 win-x64 publish output.
#endif
#ifndef ReviewedExeSha256
  #error Supply ReviewedExeSha256 from the reviewed build record.
#endif
#define ReviewedExe AddBackslash(ReviewedPublishDir) + "CenterStage.exe"
#if !FileExists(ReviewedExe)
  #error The selected publish directory does not contain CenterStage.exe.
#endif
#if LowerCase(GetSHA256OfFile(ReviewedExe)) != LowerCase(ReviewedExeSha256)
  #error The selected executable differs from the reviewed build.
#endif
#define MyAppVersion GetVersionNumbersString(ReviewedExe)
#ifndef MyAppReleaseVersion
  #define MyAppReleaseVersion MyAppVersion
#endif
#define MyAppPublisher "SJ"
#define MyAppURL "https://github.com/samonjoat/CenterStage"
#define MyAppExeName "CenterStage.exe"
#define MyAppDescription "Automatically center new windows or recenter the active window with a shortcut"

[Setup]
; Application Information
AppId={{B8F3E9A1-5C2D-4F6B-9A8E-1D3C5E7F9B2A}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
OutputDir=output
OutputBaseFilename=CenterStage-Setup-v{#MyAppReleaseVersion}
SetupIconFile=..\CenterStage.WPF\Resources\main-app-icon.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; Uninstall
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Main Application Files
Source: "{#ReviewedPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
; Start Menu Icons
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"

; Desktop Icon (optional)
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
; Launch application after installation
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
function InitializeUninstall(): Boolean;
var
  AppPath: String;
  Stream: TFileStream;
begin
  Result := True;
  AppPath := ExpandConstant('{app}\{#MyAppExeName}');
  if not FileExists(AppPath) then Exit;
  try
    { Delphi stream mode $0012 opens an existing file read/write with exclusive sharing. }
    Stream := TFileStream.Create(AppPath, $0012);
    Stream.Free;
  except
    Result := False;
    SuppressibleMsgBox('Close this installation of CenterStage using Exit in its tray menu, then run uninstall again.',
      mbInformation, MB_OK, IDOK);
  end;
end;
