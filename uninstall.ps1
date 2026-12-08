param([string]$Dir = '')
$ErrorActionPreference = 'SilentlyContinue'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($Dir) { $dst = $Dir } else {
  # 优先读安装时记录的目录（自定义 -Dir 安装也能找到）
  $rec = Join-Path $src 'install_dir.txt'
  if (Test-Path $rec) { $dst = (Get-Content $rec -Raw).Trim() } else { $dst = Join-Path $env:LOCALAPPDATA 'Falcon' }
}
Write-Host ''
Write-Host '=== 卸载游隼 Falcon ===' -ForegroundColor Cyan
Write-Host ('安装目录：' + $dst)

# 先还原系统代理，避免卸载后断网
$setproxy = Join-Path $dst 'set_proxy.ps1'
if (-not (Test-Path $setproxy)) { $setproxy = Join-Path $src 'set_proxy.ps1' }
if (Test-Path $setproxy) {
  & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $setproxy -On 0 2>&1 | Out-Null
  Write-Host '已还原系统代理设置。'
}

# 停掉并删除本项目全部计划任务（Boot 任务是 install_health.ps1 注册的，以前漏了，卸载后仍会开机自跑）
foreach ($t in 'DSH-MihomoPanel', 'DSH-MihomoCore', 'DSH-MihomoTray', 'DSH-MihomoHealth', 'DSH-MihomoBoot') {
  Stop-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue
  Unregister-ScheduledTask -TaskName $t -Confirm:$false -ErrorAction SilentlyContinue
}

# 按安装目录精确终止本项目的进程，不误杀占用端口的其他程序
Get-CimInstance Win32_Process -Filter "Name='node.exe'" | Where-Object { $_.CommandLine -like ('*' + $dst + '*server.js*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Get-CimInstance Win32_Process -Filter "Name='mihomo-windows-amd64.exe'" | Where-Object { $_.CommandLine -like ('*' + $dst + '*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
# 开着 TUN 时内核是提权进程，上面的 Stop-Process 会被拒绝并被 -ErrorAction 吞掉，
# 卸载完还会留一个带虚拟网卡的内核在跑。补一次提权停核。
$left = @(Get-CimInstance Win32_Process -Filter "Name='mihomo-windows-amd64.exe'" | Where-Object { $_.CommandLine -like ('*' + $dst + '*') })
if ($left.Count -gt 0) {
  $rc = Join-Path $dst '_restart_core.ps1'
  if (-not (Test-Path $rc)) { $rc = Join-Path $src '_restart_core.ps1' }
  if (Test-Path $rc) { & (Join-Path $PSHOME 'powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $rc -KillOnly 2>&1 | Out-Null }
  if (@(Get-CimInstance Win32_Process -Filter "Name='mihomo-windows-amd64.exe'" | Where-Object { $_.CommandLine -like ('*' + $dst + '*') }).Count -gt 0) {
    Write-Host '注意：内核没能停掉（开着 TUN 时需要管理员权限，可能被拒绝了）。请到任务管理器结束 mihomo-windows-amd64.exe。' -ForegroundColor Yellow
  }
}
Get-CimInstance Win32_Process -Filter "Name='wscript.exe'" | Where-Object { $_.CommandLine -like ('*' + $dst + '*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Get-CimInstance Win32_Process -Filter "Name='Falcon.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.ExecutablePath -and $_.ExecutablePath.IndexOf($dst, [StringComparison]::OrdinalIgnoreCase) -ge 0 } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Remove-Item (Join-Path ([Environment]::GetFolderPath('Desktop')) '游隼 Falcon.lnk') -Force -ErrorAction SilentlyContinue

$keepRoot = @('config.yaml', 'proxy_orig.json')
$keepPanel = @('nodes.json', 'state.json', 'subs.json', 'sub.json', 'results.json', 'rules.json', 'token.txt', 'secret.txt')
if ((Test-Path $dst) -and (Test-Path (Join-Path $dst 'config.yaml'))) {
  $ans = Read-Host '要保留节点和订阅配置吗？(Y 保留 / N 全删)'
  if ($ans -eq 'Y') {
    Get-ChildItem $dst -Force | Where-Object { $keepRoot -notcontains $_.Name -and $_.Name -ne 'panel' } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    Get-ChildItem (Join-Path $dst 'panel') -Force | Where-Object { $keepPanel -notcontains $_.Name } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host ('程序和自启已删除，配置保留在 ' + $dst) -ForegroundColor Green
  } else {
    Remove-Item $dst -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host '已全部删除。' -ForegroundColor Green
  }
} elseif (Test-Path $dst) {
  Remove-Item $dst -Recurse -Force -ErrorAction SilentlyContinue
  Write-Host '已全部删除。' -ForegroundColor Green
} else {
  Write-Host '安装目录不存在，已清理计划任务和代理设置。' -ForegroundColor Green
}
Write-Host ''
Read-Host '按回车关闭窗口'
