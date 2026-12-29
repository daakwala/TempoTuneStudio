; Makes the Windows installer with Inno Setup 6, after the app was published to artifacts\TempoTuneStudio.
; Usage: iscc installer.iss
#define Exe "TempoTuneStudio.exe"
#define Source "artifacts\TempoTuneStudio"
#define Entry "Software\Classes\Applications\TempoTuneStudio.exe"

[Setup]
; Identifies the app when a newer version replaces it. Never change it.
AppId={{8B0B7D0E-6C1B-4C59-9E0B-0E6F6B1D5A37}
AppName=TempoTuneStudio
AppVersion={#GetVersionNumbersString(Source + "\" + Exe)}
AppVerName=TempoTuneStudio
AppPublisher=TempoTuneStudio
; For the current user only, so no administrator is needed
PrivilegesRequired=lowest
DefaultDirName={autopf}\TempoTuneStudio
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 version 1607, the oldest that .NET 10 runs on
MinVersion=10.0.14393
WizardStyle=modern
SetupIconFile=App\Assets\icon.ico
UninstallDisplayIcon={app}\{#Exe}
ChangesAssociations=yes
Compression=lzma2
SolidCompression=yes
OutputDir=artifacts
OutputBaseFilename=TempoTuneStudio-Setup

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\TempoTuneStudio"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\TempoTuneStudio"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

; Offers the app under "Open with", without becoming the usual app for these files
[Registry]
Root: HKA; Subkey: "{#Entry}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "TempoTuneStudio"; Flags: uninsdeletekey
Root: HKA; Subkey: "{#Entry}\shell\open\command"; ValueType: string; ValueData: """{app}\{#Exe}"" ""%1"""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".mp4"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".m4v"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".mov"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".mkv"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".webm"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".avi"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".wmv"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".mpg"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".mpeg"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".ts"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".3gp"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".mp3"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".m4a"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".aac"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".wav"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".flac"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".ogg"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".opus"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".wma"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".aif"; ValueData: ""
Root: HKA; Subkey: "{#Entry}\SupportedTypes"; ValueType: string; ValueName: ".aiff"; ValueData: ""

[Run]
Filename: "{app}\{#Exe}"; Description: "{cm:LaunchProgram,TempoTuneStudio}"; Flags: nowait postinstall skipifsilent
