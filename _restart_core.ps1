$ErrorActionPreference = 'SilentlyContinue'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = Join-Path $dir 'logs\heal.log'
function W($m) { "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $m" | Add-Content -Path $log -Encoding UTF8 }
W 'restart_core begin'
Get-Process -Name 'mihomo-windows-amd64' | Stop-Process -Force
Start-Sleep -Seconds 1
Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $dir 'StartMihomo.vbs') + '"') -WindowStyle Hidden
$up = $false
for ($i = 0; $i -lt 12; $i++) {
  Start-Sleep -Seconds 2
  if (Get-Process -Name 'mihomo-windows-amd64') { $up = $true; break }
}
if (-not $up) { W 'core still down after 24s' } else { W ('core up pid=' + ((Get-Process -Name 'mihomo-windows-amd64' | Select-Object -First 1).Id)) }
W 'restart_core end'
