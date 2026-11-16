#define AppName "Lumenox"
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef AppFileVersion
  #define AppFileVersion "0.1.0.0"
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
CloseApplications=yes
RestartApplications=yes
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

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch {#AppName}"; Flags: postinstall nowait skipifsilent
