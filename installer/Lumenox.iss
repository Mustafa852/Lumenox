#define AppName "Lumenox"
#ifndef AppVersion
  #define AppVersion "2.16.0"
#endif
#ifndef AppFileVersion
  #define AppFileVersion "2.16.0.0"
#endif
#define AppExeName "Lumenox.exe"
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\win-x64"
#endif

[Setup]
AppId={{FCBBCE4C-BC92-4858-AE16-E6C0F7913425}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Mustafa852
SetupIconFile=..\assets\brand\Lumenox.ico
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
UninstallDisplayIcon={app}\{#AppExeName}
OutputDir=..\artifacts\release
OutputBaseFilename=Lumenox-Setup-win-x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
; Updates run silently while Lumenox is closing; [Run] below starts it again.
CloseApplications=yes
RestartApplications=no
Compression=lzma2/normal
SolidCompression=no
WizardStyle=modern
DisableProgramGroupPage=yes
VersionInfoVersion={#AppFileVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription=Lumenox Windows application installer
VersionInfoCompany=Mustafa852
VersionInfoProductVersion={#AppFileVersion}
VersionInfoCopyright=Copyright (C) 2026 Mustafa852

#if GetEnv("LUMENOX_SIGNING_ENABLED") == "1"
SignTool=LumenoxSign
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: postinstall nowait skipifsilent
; Silent self-update: Lumenox passes /RELAUNCH or /RELAUNCHMIN to be started again.
Filename: "{app}\{#AppExeName}"; Flags: nowait; Check: RelaunchRequested('/RELAUNCH')
Filename: "{app}\{#AppExeName}"; Parameters: "--minimized"; Flags: nowait; Check: RelaunchRequested('/RELAUNCHMIN')

[Code]
function RelaunchRequested(const Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  if not WizardSilent then
    Exit;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then
    begin
      Result := True;
      Exit;
    end;
end;
