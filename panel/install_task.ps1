$action = New-ScheduledTaskAction -Execute "wscript.exe" -Argument '"D:\Tools\mihomo\panel\StartPanel.vbs"'
$trigger = New-ScheduledTaskTrigger -AtLogOn
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
Unregister-ScheduledTask -TaskName "DSH-MihomoPanel" -Confirm:$false -ErrorAction SilentlyContinue
Register-ScheduledTask -TaskName "DSH-MihomoPanel" -Action $action -Trigger $trigger -Settings $settings -Description "mihomo node picker panel" | Out-Null
Write-Output "registered"
