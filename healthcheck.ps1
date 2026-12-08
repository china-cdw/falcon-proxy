$ErrorActionPreference = 'SilentlyContinue'
# 2 <-- 定位安装根目录
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not (Test-Path (Join-Path $dir 'mihomo-windows-amd64.exe'))) {
  $up = Split-Path -Parent $dir
  if (Test-Path (Join-Path $up 'mihomo-windows-amd64.exe')) { $dir = $up }
}
$log = [IO.Path]::Combine($dir, 'logs', 'health.log')
$cfg = Join-Path $dir 'config.yaml'
$good = $cfg + '.lastgood'
$exe = Join-Path $dir 'mihomo-windows-amd64.exe'
$state = [IO.Path]::Combine($dir, 'logs', 'health.fail')
function W($m) { "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $m" | Add-Content -Path $log -Encoding UTF8 }
function Code($url, $proxy) {
  $a = @('-s', '-o', 'NUL', '-w', '%{http_code}', '--max-time', '8', '--noproxy', '*')
  if ($proxy) { $a += '-x'; $a += $proxy }
  $a += $url
  $c = & curl.exe @a
  return ("$c").Trim()
}
function ProxyOk { return ((Code 'https://cp.cloudflare.com/generate_204' 'http://127.0.0.1:10820') -eq '204') }
function PanelOk { return ((Code 'http://127.0.0.1:10830/api/status' $null) -eq '200') }
function TrayUp { return (@(Get-Process -Name 'Falcon').Count -gt 0) }
function Streak {
  $n = 0
  if (Test-Path $state) { [void][int]::TryParse((Get-Content $state -TotalCount 1), [ref]$n) }
  return $n
}
function SetStreak($n) { Set-Content -Path $state -Value $n -Encoding ASCII }
function ReapplyProxy {
  & reg.exe add 'HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings' /v ProxyEnable /t REG_DWORD /d 1 /f | Out-Null
  & reg.exe add 'HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings' /v ProxyServer /t REG_SZ /d '127.0.0.1:10820' /f | Out-Null
}

$ok = ProxyOk
if (-not $ok) { Start-Sleep -Seconds 15; $ok = ProxyOk }
$p = PanelOk
$tray = TrayUp
if (-not $tray) {
  W 'tray down -> start tray via task'
  Start-Process -FilePath 'schtasks.exe' -ArgumentList '/Run', '/TN', 'DSH-MihomoTray' -WindowStyle Hidden
  for ($i = 0; $i -lt 10 -and -not $tray; $i++) { Start-Sleep -Milliseconds 700; $tray = TrayUp }
  W ('tray started=' + $tray)
}
if ($ok -and $p -and $tray) { W 'ok proxy=204 panel=200 tray=1'; SetStreak 0; exit 0 }
W ("bad proxy=" + $ok + " panel=" + $p + " tray=" + $tray)
if ($ok -and $p) { W 'only tray was down; core/panel untouched'; exit 0 }

$core = Get-Process -Name 'mihomo-windows-amd64' -ErrorAction SilentlyContinue
$fails = Streak
if ($ok) { $fails = 0 } else { $fails = $fails + 1 }
SetStreak $fails

# 代理不通但只有面板/托盘问题：绝不碰内核
if ($ok) {
  if (-not $p) {
    W 'panel down -> restart panel'
    $panelDir = Join-Path $dir 'panel'
    Get-CimInstance Win32_Process -Filter "Name='node.exe'" | Where-Object { $_.CommandLine -like ('*' + (Join-Path $panelDir 'server.js') + '*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $panelDir 'StartPanel.vbs') + '"') -WindowStyle Hidden
    Start-Sleep -Seconds 5
    if (-not (TrayUp)) { Start-Process -FilePath 'schtasks.exe' -ArgumentList '/Run', '/TN', 'DSH-MihomoTray' -WindowStyle Hidden }
  }
  exit 0
}

# 代理不通：内核还活着且是偶发失败时，只重新指系统代理，不杀内核
if ($core -and $fails -lt 3) {
  W ("proxy fail streak=" + $fails + ", core alive -> reapply system proxy only")
  ReapplyProxy
  exit 0
}

# 连续 3 次失败才回滚配置并重启内核
if (-not $core) {
  & $exe -t -d $dir -f $cfg 2>&1 | Out-Null
  if ($LASTEXITCODE -ne 0 -and (Test-Path $good)) {
    W 'core down and config invalid -> restore lastgood'
    Copy-Item $good $cfg -Force
  }
}
Get-CimInstance Win32_Process -Filter "Name='mihomo-windows-amd64.exe'" | Where-Object { $_.CommandLine -like ('*' + $dir + '*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Seconds 1
$guard = @(Get-CimInstance Win32_Process -Filter "Name='wscript.exe'" | Where-Object { $_.CommandLine -like '*StartMihomo.vbs*' })
if ($guard.Count -eq 0) {
  Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $dir 'StartMihomo.vbs') + '"') -WindowStyle Hidden
} else {
  W ('watchdog already running: ' + $guard.Count)
}
SetStreak 0

if (-not (PanelOk)) {
  W 'panel down -> restart panel'
  $panelDir = Join-Path $dir 'panel'
  Get-CimInstance Win32_Process -Filter "Name='node.exe'" | Where-Object { $_.CommandLine -like ('*' + (Join-Path $panelDir 'server.js') + '*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
  Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $panelDir 'StartPanel.vbs') + '"') -WindowStyle Hidden
  Start-Sleep -Seconds 5
  if (-not (TrayUp)) { Start-Process -FilePath 'schtasks.exe' -ArgumentList '/Run', '/TN', 'DSH-MihomoTray' -WindowStyle Hidden }
}

Start-Sleep -Seconds 8
if (ProxyOk) { W 'recovered' } else { W 'still bad' }