; Build the app folder first (see README), then compile this script with Inno Setup 6.
#define App "WSL Compact"
#define Exe "WslCompact.exe"
#define Source "..\Release\app"
#define Url "https://github.com/cong16-oss/WSL-Compact"
; File version 1.2.3.0 becomes 1.2.3
#define Version RemoveFileExt(GetVersionNumbersString(Source + "\" + Exe))

[Setup]
; Keep AppId unchanged. Windows uses it to recognize upgrades.
AppId={{06A4A0F1-2436-406F-BF57-6CC5C7349B18}
AppName={#App}
AppVersion={#Version}
AppVerName={#App} {#Version}
AppPublisher=cong16-oss
AppPublisherURL={#Url}
AppSupportURL={#Url}/issues
AppUpdatesURL={#Url}/releases
VersionInfoVersion={#Version}
DefaultDirName={autopf}\{#App}
DisableProgramGroupPage=yes
; Program Files protects the executable that later asks for administrator access.
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
; Never close the app automatically. It may be compacting a disk.
AppMutex=WslCompact.Running
CloseApplications=no
SetupIconFile=..\App.ico
UninstallDisplayIcon={app}\{#Exe}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\Release
OutputBaseFilename=WslCompactSetup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#App}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#App}"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Exe}"; Description: "{cm:LaunchProgram,{#App}}"; Flags: nowait postinstall skipifsilent
