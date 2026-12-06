$ErrorActionPreference = 'Stop'
$a = New-ScheduledTaskAction -Execute 'D:\Tools\mihomo\panel\Falcon.exe' -WorkingDirectory 'D:\Tools\mihomo\panel'
$t = New-ScheduledTaskTrigger -AtLogOn
$s = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
$p = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Highest
Register-ScheduledTask -TaskName 'DSH-MihomoTray' -Action $a -Trigger $t -Settings $s -Principal $p -Force | Out-Null
Start-ScheduledTask -TaskName 'DSH-MihomoTray'
Start-Sleep -Seconds 10
Get-Process Falcon -ErrorAction SilentlyContinue | Select-Object Id,ProcessName | Format-Table -AutoSize | Out-String
(Get-ScheduledTask -TaskName 'DSH-MihomoTray').State
