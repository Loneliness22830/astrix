[Setup]
AppId={{7E2B8C41-5A0D-4F6B-9C3E-A57121000001}
AppName=Astrix
AppVersion=0.1.0
DefaultDirName={autopf}\Astrix
DisableDirPage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=out
OutputBaseFilename=Astrix-Setup-0.1.0
SetupIconFile=assets\astrix.ico
UninstallDisplayIcon={app}\Astrix.exe
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "uk"; MessagesFile: "compiler:Languages\Ukrainian.isl"

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Astrix"; Filename: "{app}\Astrix.exe"
Name: "{autodesktop}\Astrix"; Filename: "{app}\Astrix.exe"

[Run]
Filename: "{app}\Astrix.exe"; Description: "Запустити Astrix"; Flags: nowait postinstall skipifsilent
