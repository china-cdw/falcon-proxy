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
  & (Join-Path $PSHOME 'powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $setproxy -On 0 2>&1 | Out-Null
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

# TUN 模式会在系统里留一张「Mihomo」虚拟网卡和一堆路由。卸载时不删掉的话，
# 那些路由还指向一个已经不存在的内核，用户会莫名其妙上不了网。
if (Get-NetAdapter -Name 'Mihomo' -ErrorAction SilentlyContinue) {
  Disable-NetAdapter -Name 'Mihomo' -Confirm:$false -ErrorAction SilentlyContinue
  Remove-NetAdapter -Name 'Mihomo' -Confirm:$false -ErrorAction SilentlyContinue
  if (Get-NetAdapter -Name 'Mihomo' -ErrorAction SilentlyContinue) {
    Write-Host '注意：TUN 虚拟网卡没能删除（需要管理员权限）。请到「设置 → 网络和 Internet → 高级网络设置」里手动删掉 Mihomo。' -ForegroundColor Yellow
  } else {
    Write-Host '已删除 TUN 虚拟网卡。'
  }
}
Remove-Item (Join-Path ([Environment]::GetFolderPath('Desktop')) '游隼 Falcon.lnk') -Force -ErrorAction SilentlyContinue

$keepRoot = @('config.yaml', 'proxy_orig.json')
$keepPanel = @('nodes.json', 'state.json', 'subs.json', 'sub.json', 'results.json', 'rules.json', 'token.txt', 'secret.txt')
if (-not (Test-Path $dst)) {
  Write-Host '安装目录不存在，已清理计划任务和代理设置。' -ForegroundColor Green
} else {
  $hasData = (Test-Path (Join-Path $dst 'config.yaml')) -or (Test-Path (Join-Path $dst 'panel\nodes.json'))
  # 默认改成保留：直接回车就整目录删掉，误按一下回车节点和订阅全没了。
  $ans = ''
  if ($hasData) { $ans = Read-Host '要保留节点和订阅配置吗？(Y 保留 / N 全删，直接回车＝保留)' }
  $full = ($ans -match '^[Nn]')
  if ($full) {
    Remove-Item $dst -Recurse -Force -ErrorAction SilentlyContinue
  } else {
    Get-ChildItem $dst -Force | Where-Object { $keepRoot -notcontains $_.Name -and $_.Name -ne 'panel' } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
    Get-ChildItem (Join-Path $dst 'panel') -Force | Where-Object { $keepPanel -notcontains $_.Name } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
  }
  # 删除会因为文件被占用而失败（内核还在跑、被安全软件锁定），
  # 上面的 -ErrorAction SilentlyContinue 又把失败吞掉 —— 不能一律打「已全部删除」。
  $expect = @()
  if (-not $full) { $expect = $keepRoot + $keepPanel }
  $left = @(Get-ChildItem $dst -Recurse -Force -ErrorAction SilentlyContinue | Where-Object { -not $_.PSIsContainer -and ($expect -notcontains $_.Name) })
  if ($left.Count -gt 0) {
    Write-Host ('注意：还有 ' + $left.Count + ' 个文件没能删除（多半是内核/面板还在运行，或被安全软件锁定）：') -ForegroundColor Yellow
    $left | Select-Object -First 8 | ForEach-Object { Write-Host ('  ' + $_.FullName) -ForegroundColor Yellow }
    if ($left.Count -gt 8) { Write-Host '  ……' -ForegroundColor Yellow }
    Write-Host '请先结束相关进程，再手动删除这个目录。' -ForegroundColor Yellow
  } elseif ($full) {
    Write-Host '已全部删除。' -ForegroundColor Green
  } else {
    Write-Host ('程序和自启已删除，配置保留在 ' + $dst) -ForegroundColor Green
  }
}
Write-Host ''
Read-Host '按回车关闭窗口'
