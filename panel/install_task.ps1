$ErrorActionPreference = 'Stop'
$panelSrc = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $panelSrc
$action = New-ScheduledTaskAction -Execute 'wscript.exe' -Argument ('"' + (Join-Path $panelSrc 'StartPanel.vbs') + '"') -WorkingDirectory $panelSrc
$trigger = New-ScheduledTaskTrigger -AtLogOn
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
$p = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName 'DSH-MihomoPanel' -Action $action -Trigger $trigger -Settings $settings -Principal $p -Force | Out-Null
Write-Output ('registered panel: ' + $panelSrc)
