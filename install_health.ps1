param([string]$Dir = '')
$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($Dir) { $dst = (Resolve-Path $Dir).Path } else { $dst = $src }
$hc = Join-Path $dst 'healthcheck.ps1'
if (-not (Test-Path $hc)) { throw ('找不到健康检查脚本：' + $hc) }
$a = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ('-NoProfile -ExecutionPolicy Bypass -File "' + $hc + '"')
$t1 = New-ScheduledTaskTrigger -AtLogOn
$t2 = New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5)
$s = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero)
$p = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
Register-ScheduledTask -TaskName 'DSH-MihomoHealth' -Action $a -Trigger @($t1, $t2) -Settings $s -Principal $p -Force | Out-Null
Write-Host ('已注册健康检查任务，脚本：' + $hc)
