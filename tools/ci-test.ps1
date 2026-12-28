param($part)
# Перевірки на сервері GitHub: самоперевірка, встановлення, видалення, порівняння з Chrome.
$ErrorActionPreference = 'Continue'
$out = "$PWD\results"; New-Item -ItemType Directory -Force $out | Out-Null
try { Set-DisplayResolution -Width 1440 -Height 900 -Force } catch { "resolution: $_" }
Add-Type -A System.Windows.Forms; "Екран: $([Windows.Forms.Screen]::PrimaryScreen.Bounds)" | Tee-Object "$out\env.txt"
$env:LUMEN_OUT = $out; $env:LUMEN_DATA = "$env:TEMP\lumen-data"; $env:LUMEN_SITES = '1'
if ($part -eq 'app') {
function Run($stage, $limit) {
  $env:LUMEN_STAGE = "$stage"
  $p = Start-Process "$PWD\publish-test\Lumen.exe" '--selftest' -PassThru
  if (-not $p.WaitForExit($limit * 1000)) { "FAIL завис на етапі $stage" | Out-File "$out\hang$stage.txt" -Encoding utf8; Stop-Process $p -Force }
  if (Test-Path "$out\selftest.txt") { Move-Item "$out\selftest.txt" "$out\test$stage.txt" -Force }
}
$only = "$env:LUMEN_MSG" -match '\[(new\d*)\]'
if (-not $only) { Run 1 620; Run 2 60 }
$env:LUMEN_SEG = "$PWD\tools\test\seg.mp4"; $env:LUMEN_DATA = "$env:TEMP\lumen-new"; Run new 420; Copy-Item "$env:LUMEN_DATA\errors.log" "$out\errors-new.txt" -ErrorAction SilentlyContinue
if ($only) { exit 0 }
$env:LUMEN_SEG = "$PWD\tools\test\seg.mp4"
for ($i=0; $i -lt 2; $i++) {
  $env:LUMEN_DATA = "$env:TEMP\lumen-film$i"; if ($i -eq 0) { $env:LUMEN_ARGS = '--process-per-site' } else { Remove-Item Env:LUMEN_ARGS }
  Run film 80; Get-Content "$out\testfilm.txt" -Encoding utf8 | ForEach-Object { $(if ($i) {'НОВЕ '} else {'БУЛО '}) + $_ } | Out-File "$out\film.txt" -Append -Encoding utf8
}
$env:LUMEN_DATA = "$env:TEMP\lumen-data"
Copy-Item "$env:LUMEN_DATA\errors.log" "$out\errors.txt" -ErrorAction SilentlyContinue
Remove-Item Env:LUMEN_DATA

}

if ($part -eq 'setup') {
# інсталятор: своя папка, ярлики, реєстр, запуск, повторне встановлення, видалення
$log = @(); $dir = "$env:TEMP\Моя папка\Lumen"
$p = Start-Process "$PWD\out\Lumen-Setup.exe" "/VERYSILENT /SUPPRESSMSGBOXES /DIR=`"$dir`" /LOG=`"$out\setup.log`"" -PassThru; $null = $p.Handle; $null = $p.WaitForExit(90000)
$log += "Інсталятор: код $($p.ExitCode), файл $([math]::Round((Get-Item out\Lumen-Setup.exe).Length/1MB,1)) МБ"
$log += "У вибраній папці: $(Test-Path "$dir\Lumen.exe"), разом $([math]::Round((Get-ChildItem $dir -Recurse | Measure-Object Length -Sum).Sum/1MB,1)) МБ"
$log += "Меню Пуск: $(Test-Path "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Lumen.lnk")"
$log += "Робочий стіл: $(Test-Path "$([Environment]::GetFolderPath('Desktop'))\Lumen.lnk")"
$log += "У списку браузерів: $((Get-ItemProperty 'HKCU:\Software\RegisteredApplications').Lumen)"
foreach ($i in 1..3) {
  $sw = [Diagnostics.Stopwatch]::StartNew(); $r = Start-Process "$dir\Lumen.exe" -PassThru
  while (-not $r.MainWindowHandle -or $r.MainWindowHandle -eq 0) { Start-Sleep -Milliseconds 10; $r.Refresh(); if ($sw.ElapsedMilliseconds -gt 20000) { break } }
  $log += "Запуск $i`: вікно за $($sw.ElapsedMilliseconds) мс"
  Start-Sleep 4; $r.Refresh(); $log += "  порожнє вікно займає $([math]::Round($r.PrivateMemorySize64/1MB)) МБ, як у Диспетчері: $([math]::Round((Get-CimInstance Win32_PerfRawData_PerfProc_Process | Where-Object IDProcess -eq $r.Id).WorkingSetPrivate/1MB)) МБ"
  if ($i -lt 3) { $r.CloseMainWindow() | Out-Null; $r.WaitForExit(8000) | Out-Null }
}
'marker' | Out-File "$env:LOCALAPPDATA\Lumen\keep.txt"
$p = Start-Process "$PWD\out\Lumen-Setup.exe" "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH=1 /DIR=`"$dir`"" -PassThru; $null = $p.Handle; $null = $p.WaitForExit(90000); Start-Sleep 5
$log += "Оновлення поверх запущеного: код $($p.ExitCode), знову запущено: $([bool](Get-Process Lumen -ErrorAction SilentlyContinue)), дані на місці: $(Test-Path "$env:LOCALAPPDATA\Lumen\keep.txt")"
Get-Process Lumen -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
$p = Start-Process "$dir\unins000.exe" '/VERYSILENT' -PassThru; $null = $p.WaitForExit(60000); Start-Sleep 5
$log += "Видалення: програми немає $(-not (Test-Path "$dir\Lumen.exe")), ярлика немає $(-not (Test-Path "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Lumen.lnk")), запису браузера немає $(-not (Get-ItemProperty 'HKCU:\Software\RegisteredApplications').Lumen)"
$log | Out-File "$out\install.txt" -Encoding utf8

}

if ($part -eq 'chrome') {
# Chrome на тих самих чотирьох сайтах
$chrome = "$env:ProgramFiles\Google\Chrome\Application\chrome.exe"
if (Test-Path $chrome) {
  $ud = "$env:TEMP\chrome-data"
  Start-Process $chrome "--user-data-dir=`"$ud`" --no-first-run --no-default-browser-check https://uk.wikipedia.org/wiki/%D0%A1%D0%B2%D1%96%D1%82%D0%BB%D0%BE https://www.youtube.com/watch?v=aqz-KE-bpKQ https://web.telegram.org/k/ https://www.tiktok.com/explore"
  Start-Sleep 65
  $c = Get-CimInstance Win32_PerfRawData_PerfProc_Process | Where-Object Name -like 'chrome*'; $m = ($c | Measure-Object WorkingSetPrivate -Sum).Sum/1MB
  "Chrome, ті самі 4 сайти: $([math]::Round($m)) МБ: $(($c | ForEach-Object { [math]::Round($_.WorkingSetPrivate/1MB) } | Sort-Object -Descending) -join ', ')" | Out-File "$out\chrome.txt" -Encoding utf8
  Add-Type -A System.Drawing; $b = New-Object Drawing.Bitmap 1440,900; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size); $b.Save("$out\chrome.png")
  Get-Process chrome | Stop-Process -Force
}
}
