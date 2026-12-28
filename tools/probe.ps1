$out="$PWD\results"; try { Set-DisplayResolution -Width 1440 -Height 900 -Force } catch {}
Add-Type -A System.Drawing,System.Windows.Forms,UIAutomationClient,UIAutomationTypes
Add-Type 'using System;using System.Runtime.InteropServices;public class M{[DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);[DllImport("user32.dll")]public static extern void mouse_event(uint f,int a,int b,uint d,UIntPtr e);[DllImport("user32.dll")]public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int t,bool r);}'
function Shot($n){$b=New-Object Drawing.Bitmap 1440,900;$g=[Drawing.Graphics]::FromImage($b);$g.CopyFromScreen(0,0,0,0,$b.Size);$b.Save("$out\$n.png")}
function Probe($n,[scriptblock]$start){
  Remove-Item "$env:LOCALAPPDATA\Lumen" -Recurse -Force -ErrorAction SilentlyContinue
  & $start; Start-Sleep 11
  Start-Process taskmgr; Start-Sleep 6
  $t=Get-Process Taskmgr | Select-Object -First 1; [M]::MoveWindow($t.MainWindowHandle,60,20,1000,830,$true)|Out-Null; Start-Sleep 3
  Shot "$n"
  $root=[Windows.Automation.AutomationElement]::FromHandle($t.MainWindowHandle)
  $all=$root.FindAll('Descendants',[Windows.Automation.Condition]::TrueCondition)
  $all | ForEach-Object { "$($_.Current.ControlType.ProgrammaticName) | $($_.Current.Name)" } | Where-Object { $_ -match 'Lumen|WebView|Edge' } | Out-File "$out\$n-tree.txt" -Encoding utf8
  Get-CimInstance Win32_Process | Where-Object Name -match 'lumen|msedgewebview2' | ForEach-Object { "$($_.ProcessId) <- $($_.ParentProcessId) $($_.Name)" } | Out-File "$out\$n-proc.txt" -Encoding utf8
  Get-Process Taskmgr,Lumen -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 3
}
$exe="$PWD\publish-test\Lumen.exe"
# як у людини: через ярлик і Провідник
$sh=New-Object -ComObject WScript.Shell
$k=$sh.CreateShortcut("$env:TEMP\L.lnk");$k.TargetPath=$exe;$k.Arguments='https://uk.wikipedia.org/';$k.Save()
Probe explorer { explorer.exe "$env:TEMP\L.lnk" }
$k=$sh.CreateShortcut("$env:TEMP\J.lnk");$k.TargetPath=$exe;$k.Arguments='--job https://uk.wikipedia.org/';$k.Save()
Probe job { explorer.exe "$env:TEMP\J.lnk" }
# пакет із власною тотожністю (режим розробника лише на тестовій машині)
reg add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock /t REG_DWORD /f /v AllowDevelopmentWithoutDevLicense /d 1 | Out-Null
Copy-Item src\assets\lumen.png publish-test\logo.png
@'
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap rescap">
  <Identity Name="Lumen.Browser" Publisher="CN=Lumen" Version="0.1.0.0" ProcessorArchitecture="x64"/>
  <Properties><DisplayName>Lumen</DisplayName><PublisherDisplayName>Lumen</PublisherDisplayName><Logo>logo.png</Logo></Properties>
  <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0"/></Dependencies>
  <Resources><Resource Language="uk-UA"/></Resources>
  <Applications><Application Id="App" Executable="Lumen.exe" EntryPoint="Windows.FullTrustApplication"><uap:VisualElements DisplayName="Lumen" Description="Lumen" BackgroundColor="transparent" Square150x150Logo="logo.png" Square44x44Logo="logo.png"/></Application></Applications>
  <Capabilities><rescap:Capability Name="runFullTrust"/></Capabilities>
</Package>
'@ | Out-File publish-test\AppxManifest.xml -Encoding utf8
Add-AppxPackage -Register publish-test\AppxManifest.xml *>&1 | Out-File "$out\appx.txt" -Encoding utf8
Get-AppxPackage Lumen.Browser | Out-File "$out\appx.txt" -Append -Encoding utf8
$pfn=(Get-AppxPackage Lumen.Browser).PackageFamilyName
Probe package { explorer.exe "shell:AppsFolder\$pfn!App"; Start-Sleep 5; & $exe 'https://uk.wikipedia.org/' }
