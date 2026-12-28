; Один файл-інсталятор. Права адміністратора не потрібні.
#ifndef LumenVer
  #define LumenVer "0.1.0"
#endif
[Setup]
AppId={{5B1D6B7E-3C0A-4E55-9A77-1F0C6C4E1A01}
AppName=Lumen
AppVersion={#LumenVer}
AppVerName=Lumen {#LumenVer}
AppPublisher=Lumen
VersionInfoVersion={#LumenVer}
DefaultDirName={autopf}\Lumen
DisableDirPage=no
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
PrivilegesRequired=lowest
MinVersion=10.0.17763
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=out
OutputBaseFilename=Lumen-Setup
SetupIconFile=src\assets\lumen.ico
UninstallDisplayIcon={app}\Lumen.exe
UninstallDisplayName=Lumen
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
RestartApplications=no
ChangesAssociations=yes

[Languages]
Name: "uk"; MessagesFile: "compiler:Languages\Ukrainian.isl"

[Tasks]
Name: desktopicon; Description: "Значок на робочому столі"

[Files]
Source: "publish\*"; DestDir: "{app}"; Excludes: "*.pdb,*.xml,Microsoft.Web.WebView2.WinForms.dll,\runtimes\win-x86\*,\runtimes\win-arm64\*"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Lumen"; Filename: "{app}\Lumen.exe"; AppUserModelID: "Lumen.Browser"
Name: "{autodesktop}\Lumen"; Filename: "{app}\Lumen.exe"; AppUserModelID: "Lumen.Browser"; Tasks: desktopicon

[Registry]
; Щоб Windows показувала Lumen у списку браузерів
Root: HKA; Subkey: "Software\Classes\LumenHTML"; ValueType: string; ValueData: "Сторінка Lumen"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\LumenHTML"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\LumenHTML\Application"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Lumen"
Root: HKA; Subkey: "Software\Classes\LumenHTML\DefaultIcon"; ValueType: string; ValueData: "{app}\Lumen.exe,0"
Root: HKA; Subkey: "Software\Classes\LumenHTML\shell\open\command"; ValueType: string; ValueData: """{app}\Lumen.exe"" ""%1"""
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\Lumen"; ValueType: string; ValueData: "Lumen"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\Lumen\DefaultIcon"; ValueType: string; ValueData: "{app}\Lumen.exe,0"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\Lumen\shell\open\command"; ValueType: string; ValueData: """{app}\Lumen.exe"""
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\Lumen\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "Lumen"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\Lumen\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: "{app}\Lumen.exe,0"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\Lumen\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Легкий браузер"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\Lumen\Capabilities\URLAssociations"; ValueType: string; ValueName: "http"; ValueData: "LumenHTML"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\Lumen\Capabilities\URLAssociations"; ValueType: string; ValueName: "https"; ValueData: "LumenHTML"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".htm"; ValueData: "LumenHTML"
Root: HKA; Subkey: "Software\Clients\StartMenuInternet\Lumen\Capabilities\FileAssociations"; ValueType: string; ValueName: ".html"; ValueData: "LumenHTML"
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "Lumen"; ValueData: "Software\Clients\StartMenuInternet\Lumen\Capabilities"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Lumen.exe"; Description: "Відкрити Lumen"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Lumen.exe"; Flags: nowait; Check: Relaunch

[Code]
function Relaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;

function HasWebView2: Boolean;
var v: String;
begin
  Result := (RegQueryStringValue(HKLM32, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', v) and (v <> '') and (v <> '0.0.0.0'))
    or (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', v) and (v <> '') and (v <> '0.0.0.0'));
end;

{ WebView2 вже є в Windows 11 та оновленій Windows 10. Якщо раптом немає, беремо з сайту Microsoft. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var code: Integer;
begin
  Result := '';
  if HasWebView2 then Exit;
  try
    DownloadTemporaryFile('https://go.microsoft.com/fwlink/p/?LinkId=2124703', 'WebView2Setup.exe', '', nil);
    Exec(ExpandConstant('{tmp}\WebView2Setup.exe'), '/silent /install', '', SW_SHOW, ewWaitUntilTerminated, code);
  except
    Result := 'Не вдалося завантажити компонент WebView2. Перевірте інтернет і запустіть інсталятор ще раз.';
  end;
end;

procedure CurUninstallStepChanged(s: TUninstallStep);
begin
  if (s = usPostUninstall) and DirExists(ExpandConstant('{localappdata}\Lumen')) and not UninstallSilent then
    if MsgBox('Видалити також закладки, історію, паролі та налаштування Lumen?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{localappdata}\Lumen'), True, True, True);
end;
