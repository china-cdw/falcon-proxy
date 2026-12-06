$ErrorActionPreference = 'Stop'
$panelSrc = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $panelSrc
$exe = Join-Path $root 'Falcon.exe'
if (-not (Test-Path $exe)) { throw ('找不到 Falcon.exe：' + $exe) }
$a = New-ScheduledTaskAction -Execute $exe -WorkingDirectory $root
$t = New-ScheduledTaskTrigger -AtLogOn
$s = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
$p = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName 'DSH-MihomoTray' -Action $a -Trigger $t -Settings $s -Principal $p -Force | Out-Null
Write-Output ('registered tray: ' + $exe)
