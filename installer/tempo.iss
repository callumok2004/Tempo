#define NameLong "Tempo"
#define DirName "Tempo"
#define ExeBasename "Tempo"
#define AppUserId "Tempo.App"

[Setup]
AppId={{6F2C4E1A-8B3D-4F7A-9C2E-5D1B0A7E3F49}
AppName={#NameLong}
AppVerName={#NameLong} {#Version}
AppVersion={#Version}
VersionInfoVersion={#Version}
AppPublisher={#NameLong}
DefaultDirName={userpf}\{#DirName}
DefaultGroupName={#NameLong}
DisableProgramGroupPage=yes
AllowNoIcons=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutputDir}
OutputBaseFilename=TempoSetup-x64-{#Version}
SetupIconFile={#AssetsDir}\tempo.ico
UninstallDisplayIcon={app}\{#ExeBasename}.exe
UninstallDisplayName={#NameLong}
Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes
#ifdef CompressionThreads
LZMANumBlockThreads={#CompressionThreads}
#endif
MinVersion=10.0.19041
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
CloseApplications=force
RestartApplications=no
SourceDir={#SourceDir}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\Voice\*"
Type: files; Name: "{app}\{#ExeBasename}.deps.json"
Type: files; Name: "{app}\{#ExeBasename}.runtimeconfig.json"

[Files]
Source: "*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#NameLong}"; Filename: "{app}\{#ExeBasename}.exe"; AppUserModelID: "{#AppUserId}"
Name: "{autodesktop}\{#NameLong}"; Filename: "{app}\{#ExeBasename}.exe"; AppUserModelID: "{#AppUserId}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#ExeBasename}.exe"; Description: "{cm:LaunchProgram,{#NameLong}}"; Flags: nowait postinstall skipifsilent

[Registry]
Root: HKCU; Subkey: "Software\Classes\Applications\{#ExeBasename}.exe"; ValueType: none; ValueName: ""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\{#ExeBasename}.exe\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#ExeBasename}.exe"
