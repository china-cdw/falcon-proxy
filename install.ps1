param([string]$Dir = '')
$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($Dir) { $dst = $Dir } else { $dst = Join-Path $env:LOCALAPPDATA 'Falcon' }
$panelSrc = Join-Path $src 'panel'
$panelDst = Join-Path $dst 'panel'

Write-Host ''
Write-Host '=== 游隼 Falcon 安装 ===' -ForegroundColor Cyan
Write-Host ('安装目录：' + $dst)
Write-Host '本程序会注册开机自启任务（当前用户权限），并在你点「开启代理」时临时修改系统代理设置，退出或关闭时会还原。' -ForegroundColor Yellow

if (Get-Process -Name 'Falcon' -ErrorAction SilentlyContinue) {
  Write-Host '游隼正在运行。请先到右下角托盘图标右键 → 退出，再重新运行安装。' -ForegroundColor Yellow
  Read-Host '按回车关闭'
  exit 1
}

# 升级：先停掉本项目的后台进程，避免文件占用和半更新
# （Boot 是 install_health.ps1 注册的，漏了它的话升级过程中它会拿旧脚本跑）
foreach ($t in 'DSH-MihomoPanel', 'DSH-MihomoCore', 'DSH-MihomoTray', 'DSH-MihomoHealth', 'DSH-MihomoBoot') {
  Stop-ScheduledTask -TaskName $t -ErrorAction SilentlyContinue
}
Get-CimInstance Win32_Process -Filter "Name='node.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -like ('*' + $dst + '\*server.js*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Get-CimInstance Win32_Process -Filter "Name='mihomo-windows-amd64.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -like ('*' + $dst + '\*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Get-CimInstance Win32_Process -Filter "Name='wscript.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -like ('*' + $dst + '\*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Seconds 2

# 开着 TUN 时内核是提权进程，上面的 Stop-Process 会被拒绝（并被 SilentlyContinue 吞掉）。
# 接下来覆盖 exe 会撞共享冲突，整个安装当场中断 —— 而任务已经停掉、系统代理还指着死端口，
# 用户就直接断网了。杀不干净就请求提权再杀一次。
# 必须用安装目录里那份 _restart_core.ps1：它按自己的路径定位 $dir，只认 $dst 下的内核进程。
# 拿安装包目录（$src）那份去跑，它找的是 $src 下的内核，一个都匹配不上，白弹一次 UAC。
$dstCore = Join-Path $dst '_restart_core.ps1'
$srcCore = Join-Path $src '_restart_core.ps1'
function CoresLeft { return @(Get-CimInstance Win32_Process -Filter "Name='mihomo-windows-amd64.exe'" -ErrorAction SilentlyContinue | Where-Object { $_.CommandLine -like ('*' + $dst + '\*') }) }
if ((CoresLeft).Count -gt 0) {
  Write-Host '内核还在运行（开着 TUN 时需要管理员权限才能停掉），正在请求提权…' -ForegroundColor Yellow
  try {
    $rc = $null
    if (Test-Path $dstCore) { $rc = $dstCore } elseif (Test-Path $srcCore) { $rc = $srcCore }
    if ($rc) {
      $child = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -Verb RunAs -WindowStyle Hidden -PassThru -ErrorAction Stop -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File "' + $rc + '" -KillOnly')
      if ($child) { $child.WaitForExit(90000) | Out-Null }
    } else {
      Write-Host '  找不到 _restart_core.ps1，无法提权停核。' -ForegroundColor Yellow
    }
  } catch { Write-Host ('提权停核失败：' + $_.Exception.Message) -ForegroundColor Yellow }
  # 提权完了必须复查：UAC 被取消、或者脚本压根没跑，内核还活着，
  # 这时候照样去覆盖 exe 只会撞共享冲突，不如现在就停手，别把系统弄成半成品。
  if ((CoresLeft).Count -gt 0) {
    Write-Host '内核没能停掉，无法覆盖程序文件。请到任务管理器结束 mihomo-windows-amd64.exe（开着 TUN 的话需要管理员权限），再重新运行安装。' -ForegroundColor Yellow
    $sp0 = Join-Path $dst 'set_proxy.ps1'; if (-not (Test-Path $sp0)) { $sp0 = Join-Path $src 'set_proxy.ps1' }
    if ((Test-Path (Join-Path $dst 'proxy_orig.json')) -and (Test-Path $sp0)) {
      & (Join-Path $PSHOME 'powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $sp0 -On 0 2>&1 | Out-Null
      Write-Host '已还原系统代理设置，你现在可以正常上网。' -ForegroundColor Green
    }
    Read-Host '按回车关闭窗口'
    exit 1
  }
}

New-Item -ItemType Directory -Force -Path $dst | Out-Null
New-Item -ItemType Directory -Force -Path $panelDst | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $dst 'logs') | Out-Null

# 只覆盖程序文件，保留用户的配置和节点（旧版本升级不丢数据）
# 复制失败不能就这么断掉：任务已经停了、系统代理还指着原来的端口，一旦中断用户直接断网。
# 捕获到异常先还原系统代理、说清楚，再退出。
try {
  $rootFiles = @('Falcon.exe', 'node.exe', 'mihomo-windows-amd64.exe', 'StartMihomo.vbs', '_restart_core.ps1', 'fix_proxy.bat', 'healthcheck.ps1', 'install_health.ps1', 'set_proxy.ps1', 'uninstall.ps1', '使用说明.txt')
  foreach ($f in $rootFiles) {
    $p = Join-Path $src $f
    if (Test-Path $p) { Copy-Item $p $dst -Force }
  }
  # metacubexd 外部面板资源：整目录覆盖到安装目录，config 里 external-ui: ui 按工作目录解析。
  # 旧版没有 ui 目录，这里补上；它是程序文件，不保留用户的旧副本。
  $uiSrc = Join-Path $src 'ui'
  if (Test-Path (Join-Path $uiSrc 'index.html')) {
    Copy-Item $uiSrc (Join-Path $dst 'ui') -Recurse -Force
  }
  $keep = @('nodes.json', 'state.json', 'subs.json', 'sub.json', 'results.json', 'rules.json', 'guard.json', 'token.txt', 'secret.txt', 'server.log', 'server.log.1', 'desk.log')
  # 升级前清掉过期 PID 文件：留着会让托盘按旧 PID 误杀无关进程
  foreach ($pf in @((Join-Path $panelDst 'server.pid'), (Join-Path $dst 'core.pid'))) { Remove-Item $pf -Force -ErrorAction SilentlyContinue }
  Get-ChildItem $panelSrc -File | Where-Object { $keep -notcontains $_.Name } | ForEach-Object {
    Copy-Item $_.FullName $panelDst -Force
  }
} catch {
  Write-Host ('复制文件失败：' + $_.Exception.Message) -ForegroundColor Yellow
  # 不能无条件还原系统代理：如果是全新安装、或者用户本来就自己配了代理/PAC，
  # 根本没有我们的备份，这时去调 set_proxy -On 0 会把他自己的 ProxyServer/AutoConfigURL 直接删掉，
  # 而且没有任何备份可以救回来。只有确认代理是我们开的才还原。
  $sp = Join-Path $dst 'set_proxy.ps1'; if (-not (Test-Path $sp)) { $sp = Join-Path $src 'set_proxy.ps1' }
  $regK = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
  $curSrv = ''
  try { $curSrv = [string](Get-ItemProperty -Path $regK -Name ProxyServer -ErrorAction SilentlyContinue).ProxyServer } catch { $curSrv = '' }
  $ours = ($curSrv -eq '127.0.0.1:10820')
  if ((Test-Path (Join-Path $dst 'proxy_orig.json')) -or $ours) {
    if (Test-Path $sp) { & (Join-Path $PSHOME 'powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $sp -On 0 2>&1 | Out-Null }
    Write-Host '已还原系统代理设置。' -ForegroundColor Green
  } else {
    Write-Host '系统代理不是游隼设置的，保持原样没有改动。' -ForegroundColor Green
  }
  Write-Host '请先结束 mihomo 相关进程（开着 TUN 的话需管理员权限），再重新运行安装。' -ForegroundColor Yellow
  Read-Host '按回车关闭窗口'
  exit 1
}

# 内核：优先用发布包自带的；没有则联网下载并校验 SHA256
$CORE_VER = 'v1.19.34'
$CORE_SHA = 'f6b855de8722781caea62686f0301f89625fc558d48c1103ffdd98dad7f7f488'
$core = Join-Path $dst 'mihomo-windows-amd64.exe'
if (-not (Test-Path $core)) {
  if (-not $CORE_SHA) {
    Write-Host '' 
    Write-Host '安装包内没有内核，且未配置校验值。请下载官方内核放进本目录后重跑安装：' -ForegroundColor Yellow
    Write-Host '  https://github.com/MetaCubeX/mihomo/releases/tag/' + $CORE_VER
    Write-Host ('  解压后改名为 mihomo-windows-amd64.exe，放到 ' + $dst)
  } else {
    Write-Host ('第一次安装：正在下载内核 ' + $CORE_VER + '（约 22 MB）并校验…')
    try {
      $url = 'https://github.com/MetaCubeX/mihomo/releases/download/' + $CORE_VER + '/mihomo-windows-amd64-' + $CORE_VER + '.zip'
      $tmp = Join-Path $env:TEMP ('falcon-core-' + [guid]::NewGuid().ToString('N') + '.zip')
      Invoke-WebRequest -Uri $url -OutFile $tmp -TimeoutSec 300 -UseBasicParsing
      $hash = (Get-FileHash -Algorithm SHA256 $tmp).Hash.ToLowerInvariant()
      if ($hash -ne $CORE_SHA.ToLowerInvariant()) { throw ('内核校验失败：期望 ' + $CORE_SHA + '，实际 ' + $hash) }
      $unz = Join-Path $env:TEMP ('falcon-core-' + [guid]::NewGuid().ToString('N'))
      Expand-Archive -Path $tmp -DestinationPath $unz -Force
      $exe = Get-ChildItem $unz -Filter 'mihomo*.exe' -Recurse | Select-Object -First 1
      if (-not $exe) { throw '解压后没找到 exe' }
      Copy-Item $exe.FullName $core -Force
      Remove-Item $tmp, $unz -Recurse -Force -ErrorAction SilentlyContinue
      Write-Host ('内核已就位并通过校验：' + $core)
    } catch {
      Write-Host ('内核下载或校验失败：' + $_.Exception.Message) -ForegroundColor Yellow
      Write-Host '请手动下载官方内核放进本目录后重跑安装。' -ForegroundColor Yellow
    }
  }
}

# 开机自启：当前用户权限（非最高权限，避免提权面）
$trg = New-ScheduledTaskTrigger -AtLogOn
$panelAct = New-ScheduledTaskAction -Execute 'wscript.exe' -Argument ('"' + (Join-Path $panelDst 'StartPanel.vbs') + '"') -WorkingDirectory $panelDst
$coreAct = New-ScheduledTaskAction -Execute 'wscript.exe' -Argument ('"' + (Join-Path $dst 'StartMihomo.vbs') + '"') -WorkingDirectory $dst
$trayAct = New-ScheduledTaskAction -Execute (Join-Path $dst 'Falcon.exe') -WorkingDirectory $dst
$principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
try {
  Register-ScheduledTask -TaskName 'DSH-MihomoPanel' -Action $panelAct -Trigger $trg -Principal $principal -Force | Out-Null
  Register-ScheduledTask -TaskName 'DSH-MihomoCore' -Action $coreAct -Trigger $trg -Principal $principal -Force | Out-Null
  Register-ScheduledTask -TaskName 'DSH-MihomoTray' -Action $trayAct -Trigger $trg -Principal $principal -Force | Out-Null
} catch {
  Write-Host ('注册自启任务失败：' + $_.Exception.Message) -ForegroundColor Yellow
}

# 自愈（每 5 分钟自检 + 登录时先保上网）：install_health.ps1 一直随包发布，却从来没有任何脚本调用它，
# 所以装完之后这套东西一次都不会跑，「一键修好」之外完全没有兜底。这里补上。
# 注意它注册的是 RunLevel Highest（最高权限）的任务 —— 自检要停掉提权启动的 TUN 内核、
# 要开关虚拟网卡，普通权限做不到。注册失败不影响主安装流程。
$ih = Join-Path $src 'install_health.ps1'
if (Test-Path $ih) {
  try {
    & (Join-Path $PSHOME 'powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $ih -Dir $dst
  } catch {
    Write-Host ('注册自愈任务失败：' + $_.Exception.Message) -ForegroundColor Yellow
  }
} else {
  Write-Host '  缺 install_health.ps1（跳过，自愈不会生效）' -ForegroundColor Yellow
}

# 记录实际安装目录，供卸载脚本读取（自定义 -Dir 时也能找到）
try { Set-Content -Path (Join-Path $dst 'install_dir.txt') -Value $dst -Encoding UTF8 } catch { }

# 桌面快捷方式
$ws = New-Object -ComObject WScript.Shell
$lnk = $ws.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) '游隼 Falcon.lnk'))
$lnk.TargetPath = Join-Path $dst 'Falcon.exe'
$lnk.WorkingDirectory = $dst
$lnk.Description = '游隼 Falcon 代理客户端'
$lnk.Save()

Write-Host '启动后台…'
Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $panelDst 'StartPanel.vbs') + '"')
Start-Sleep -Seconds 3
if (Test-Path $core) {
  Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $dst 'StartMihomo.vbs') + '"')
  Start-Sleep -Seconds 2
}
Start-Process -FilePath (Join-Path $dst 'Falcon.exe')
Start-Sleep -Seconds 2

Write-Host ''
if (-not (Test-Path $core)) {
  Write-Host '注意：内核尚未就位，代理功能不可用。请按上面的说明手动放入内核。' -ForegroundColor Yellow
} else {
  Write-Host '装好了。' -ForegroundColor Green
}
Write-Host '右下角会看到绿色小圆点，就是它在工作。'
Write-Host '第一次用：右键托盘图标 → 打开面板 → 在「订阅」里粘贴你的订阅地址 → 保存。'
Write-Host ''
Read-Host '按回车关闭窗口'
