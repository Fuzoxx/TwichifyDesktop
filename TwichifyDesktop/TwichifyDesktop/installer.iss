; Installateur de Twichify Desktop (Inno Setup 6). Voir build-installer.ps1.
[Setup]
AppId={{7B0E3C52-6C1A-4F0B-9E57-2D4A8C1F5A90}
AppName=Twichify Desktop
AppVersion=4.0.0
AppPublisher=Twichify
DefaultDirName={localappdata}\Programs\Twichify Desktop
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=dist
OutputBaseFilename=TwichifyDesktop-Setup-4.0.0
SetupIconFile=app.ico
UninstallDisplayIcon={app}\TwichifyDesktop.exe
AppMutex=TwichifyDesktop.Instance
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "desktopicon"; Description: "Créer un raccourci sur le Bureau"

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Twichify Desktop"; Filename: "{app}\TwichifyDesktop.exe"
Name: "{autodesktop}\Twichify Desktop"; Filename: "{app}\TwichifyDesktop.exe"; Tasks: desktopicon

[Registry]
; Retire « Lancer avec Windows » à la désinstallation (l'application crée elle-même la valeur).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Twichify Desktop"; ValueType: none; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\TwichifyDesktop.exe"; Description: "Lancer Twichify Desktop"; Flags: nowait postinstall skipifsilent
