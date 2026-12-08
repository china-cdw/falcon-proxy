param([string]$Dir = '')
$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($Dir) { $dst = (Resolve-Path $Dir).Path } else { $dst = $src }
$hc = Join-Path $dst 'healthcheck.ps1'
if (-not (Test-Path $hc)) { throw ('找不到健康检查脚本：' + $hc) }
$s = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero)
# 每 5 分钟自检：代理挂了先保上网，再修内核
$a1 = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ('-NoProfile -ExecutionPolicy Bypass -File "' + $hc + '"')
$t1 = New-ScheduledTaskTrigger -AtLogOn
$t2 = New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5)
$p = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Highest
Register-ScheduledTask -TaskName 'DSH-MihomoHealth' -Action $a1 -Trigger @($t1, $t2) -Settings $s -Principal $p -Force | Out-Null
Write-Host ('已注册健康检查任务，脚本：' + $hc)
# 登录时先保上网（关代理），代理通了再自动打开
$a2 = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ('-NoProfile -ExecutionPolicy Bypass -File "' + $hc + '" -Boot')
$t3 = New-ScheduledTaskTrigger -AtLogOn
$s2 = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -MultipleInstances Parallel -ExecutionTimeLimit ([TimeSpan]::Zero)
Register-ScheduledTask -TaskName 'DSH-MihomoBoot' -Action $a2 -Trigger $t3 -Settings $s2 -Principal $p -Force | Out-Null
Write-Host '已注册登录自愈任务（先让你上网，再恢复代理）'