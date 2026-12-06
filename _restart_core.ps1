$ErrorActionPreference = 'SilentlyContinue'
$dir = 'D:\Tools\mihomo'
$log = Join-Path $dir 'logs\heal.log'
function W($m) { "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $m" | Add-Content -Path $log -Encoding UTF8 }
W 'restart_core begin'
Get-Process -Name 'mihomo-windows-amd64' | Stop-Process -Force
Start-Sleep -Seconds 1
Start-ScheduledTask -TaskName 'DSH-MihomoProxy'
$up = $false
for ($i = 0; $i -lt 12; $i++) {
  Start-Sleep -Seconds 2
  if (Get-Process -Name 'mihomo-windows-amd64') { $up = $true; break }
}
if (-not $up) {
  W 'task did not start core -> launch daemon vbs'
  Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $dir 'StartMihomo.vbs') + '"') -WindowStyle Hidden
  Start-Sleep -Seconds 6
}
$p = Get-Process -Name 'mihomo-windows-amd64'
if ($p) { W ('core up pid=' + ($p | Select-Object -First 1).Id) } else { W 'core still down' }
W 'restart_core end'
