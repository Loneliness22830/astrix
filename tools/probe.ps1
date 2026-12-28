$out="$PWD\results"; try { Set-DisplayResolution -Width 1440 -Height 900 -Force } catch {}
Add-Type -A System.Drawing,System.Windows.Forms,UIAutomationClient,UIAutomationTypes
Add-Type 'using System;using System.Runtime.InteropServices;public class M{[DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);[DllImport("user32.dll")]public static extern void mouse_event(uint f,int a,int b,uint d,UIntPtr e);[DllImport("user32.dll")]public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int t,bool r);}'
function Shot($n){$b=New-Object Drawing.Bitmap 1440,900;$g=[Drawing.Graphics]::FromImage($b);$g.CopyFromScreen(0,0,0,0,$b.Size);$b.Save("$out\$n.png")}
function Probe($n){
  $env:LUMEN_DATA="$env:TEMP\p-$n"
  $l=Start-Process "$PWD\publish-test\Lumen.exe" 'https://uk.wikipedia.org/' -PassThru; Start-Sleep 9
  $t=Start-Process taskmgr -PassThru; Start-Sleep 6
  $t=Get-Process Taskmgr | Select-Object -First 1; [M]::MoveWindow($t.MainWindowHandle,60,20,1000,830,$true)|Out-Null; Start-Sleep 2
  Shot "$n-1"
  $root=[Windows.Automation.AutomationElement]::FromHandle($t.MainWindowHandle)
  $all=$root.FindAll('Descendants',[Windows.Automation.Condition]::TrueCondition)
  $all | ForEach-Object { "$($_.Current.ControlType.ProgrammaticName) | $($_.Current.Name)" } | Where-Object { $_ -match 'Lumen|WebView|Edge' } | Out-File "$out\$n-tree.txt" -Encoding utf8
  Get-CimInstance Win32_Process | Where-Object Name -match 'lumen|msedgewebview2' | ForEach-Object { "$($_.ProcessId) <- $($_.ParentProcessId) $($_.Name) $($_.CommandLine)" } | Out-File "$out\$n-proc.txt" -Encoding utf8
  $row=$all | Where-Object { $_.Current.Name -like 'Lumen*' } | Select-Object -First 1
  if($row){$r=$row.Current.BoundingRectangle;"$r" | Out-File "$out\$n-row.txt"}
  [M]::SetCursorPos(131,224)|Out-Null;[M]::mouse_event(2,0,0,0,[UIntPtr]::Zero);[M]::mouse_event(4,0,0,0,[UIntPtr]::Zero);Start-Sleep 2
  Shot "$n-2"
  Get-Process Taskmgr,Lumen -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 3
}
Probe id
$env:LUMEN_NOID='1'; Probe noid
