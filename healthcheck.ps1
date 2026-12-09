param([switch]$Boot, [switch]$Fix, [switch]$Rescue)
$ErrorActionPreference = 'SilentlyContinue'

# 游隼 Falcon 自检 / 自愈脚本
# 模式：默认(每5分钟) / -Boot(登录) / -Fix(一键修复) / -Rescue(一键恢复上网)
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not (Test-Path ([IO.Path]::Combine($dir, 'mihomo-windows-amd64.exe')))) {
  $up = Split-Path -Parent $dir
  if (Test-Path ([IO.Path]::Combine($up, 'mihomo-windows-amd64.exe'))) { $dir = $up }
}
$logDir = [IO.Path]::Combine($dir, 'logs')
# 日志目录不保证存在：pack.ps1 打 zip 时不含空目录，绿色版第一次跑就没 logs，
# 后面 SetStreak / WantSave 全部静默失败，$fails 永远是 1，永远不会升级到「重启内核」。
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log    = [IO.Path]::Combine($logDir, 'health.log')
$fixLog = [IO.Path]::Combine($logDir, 'fix.log')
$state  = [IO.Path]::Combine($logDir, 'health.fail')
$want   = [IO.Path]::Combine($logDir, 'proxy.want')
$panelDir = [IO.Path]::Combine($dir, 'panel')
$cfg  = [IO.Path]::Combine($dir, 'config.yaml')
$good = $cfg + '.lastgood'
$exe  = [IO.Path]::Combine($dir, 'mihomo-windows-amd64.exe')
$bs = [char]92
$regKey = 'HKCU' + $bs + 'Software' + $bs + 'Microsoft' + $bs + 'Windows' + $bs + 'CurrentVersion' + $bs + 'Internet Settings'

function W($m) { ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $m) | Add-Content -Path $log -Encoding UTF8 }
function F($m) { ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $m) | Add-Content -Path $fixLog -Encoding UTF8 }
function Code($url, $proxy) {
  # curl 的 --noproxy '*' 会把 -x 一起压掉（变成不走任何代理的直连），而 curl 自己不报错。
  # 于是 ProxyOk 实际一直在测「直连」：代理挂了照样 204，自检永远发现不了，
  # 还会据此把系统代理打开指向一个死端口，用户直接断网。
  # 走代理时换成一个不可能匹配的主机名：既保住 -x，也顶掉环境变量里的 no_proxy。
  # （不能用 --noproxy '' —— PowerShell 会把空字符串参数吞掉，下一个参数会被当成它的值。）
  $np = '*'
  if ($proxy) { $np = '0' }
  $a = @('-s', '-o', 'NUL', '-w', '%{http_code}', '--max-time', '7', '--noproxy', $np)
  if ($proxy) { $a += '-x'; $a += $proxy }
  $a += $url
  $out = & curl.exe @a
  return (('' + $out).Trim())
}
function ProxyOk  { return ((Code 'https://cp.cloudflare.com/generate_204' 'http://127.0.0.1:10820') -eq '204') }
function DirectOk { return ((Code 'https://cp.cloudflare.com/generate_204' $null) -eq '204') }
function PanelOk  { return ((Code 'http://127.0.0.1:10830/api/status' $null) -eq '200') }
function TrayUp   { return (@(Get-Process -Name 'Falcon').Count -gt 0) }
function CoreAlive{ return (@(Get-Process -Name 'mihomo-windows-amd64').Count -gt 0) }
function Streak { $n = 0; if (Test-Path $state) { [void][int]::TryParse((Get-Content $state -TotalCount 1), [ref]$n) }; return $n }
function SetStreak($n) { Set-Content -Path $state -Value $n -Encoding ASCII }
function PanelStatus {
  try { return (Invoke-RestMethod -Uri 'http://127.0.0.1:10830/api/status' -TimeoutSec 4) } catch { return $null }
}
function ProxyOnNow {
  $k = Get-ItemProperty -Path $regKey
  if ($k -and $k.ProxyEnable -eq 1 -and (('' + $k.ProxyServer) -like '*10820*')) { return $true }
  return $false
}
# 原来这里直接 reg.exe 改注册表，既不备份也不还原 ProxyOverride，而 set_proxy.ps1 的
# 备份文件里压根没存 ProxyOverride —— 于是用户自己的绕过列表（内网 OA、银行客户端那些）
# 会被这条硬编码值永久覆盖掉，事后还原也找不回来。
# 统一走 set_proxy.ps1：它会备份/还原 ProxyEnable、ProxyServer、AutoConfigURL、ProxyOverride。
function ProxyOnForce {
  $sp = [IO.Path]::Combine($dir, 'set_proxy.ps1')
  if (Test-Path $sp) {
    & (Join-Path $PSHOME 'powershell.exe') -NoProfile -ExecutionPolicy Bypass -File $sp -On 1 | Out-Null
    if ($LASTEXITCODE -eq 0) { return }
  }
  # 脚本缺失/失败时的兜底：只动 ProxyEnable 和 ProxyServer，绝不能碰 ProxyOverride。
  & reg.exe add $regKey /v ProxyEnable /t REG_DWORD /d 1 /f | Out-Null
  & reg.exe add $regKey /v ProxyServer /t REG_SZ /d '127.0.0.1:10820' /f | Out-Null
}
function ProxyOff { & reg.exe add $regKey /v ProxyEnable /t REG_DWORD /d 0 /f | Out-Null }
function TunAdapter { return (Get-NetAdapter -Name 'Mihomo' -ErrorAction SilentlyContinue) }
function TunOn  { $a = TunAdapter; if ($a -and $a.Status -ne 'Up') { Enable-NetAdapter -Name 'Mihomo' -Confirm:$false -ErrorAction SilentlyContinue } }
function TunOff { $a = TunAdapter; if ($a -and $a.Status -eq 'Up') { Disable-NetAdapter -Name 'Mihomo' -Confirm:$false -ErrorAction SilentlyContinue } }
# 用户到底想不想要 TUN，看面板落盘的 state.json，不要自己猜。
# 否则用户点「一键恢复上网」把 TUN 关掉之后，5 分钟后自检又会把它打开，直连被推翻。
function TunWanted {
  try {
    $s = Get-Content -Path ([IO.Path]::Combine($panelDir, 'state.json')) -Raw | ConvertFrom-Json
    return [bool]$s.tun
  } catch { return $false }
}
# 用户意图：1=想用代理（默认），0=用户自己关了。只在一切正常时跟随面板状态更新。
function WantOn {
  $p = 1
  if (Test-Path $want) { [void][int]::TryParse((Get-Content $want -TotalCount 1), [ref]$p) }
  return ($p -eq 1)
}
function WantSave($v) { Set-Content -Path $want -Value $v -Encoding ASCII }
function KillCores {
  Get-CimInstance Win32_Process -Filter ("Name='mihomo-windows-amd64.exe'") | Where-Object { $_.CommandLine -like ('*' + $dir + '\*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
}
function CoresLeft { return @(Get-CimInstance Win32_Process -Filter ("Name='mihomo-windows-amd64.exe'") | Where-Object { $_.CommandLine -like ('*' + $dir + '\*') }) }
function IsAdmin {
  try { return ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) } catch { return $false }
}
# TUN 开着时内核是提权进程，普通权限杀不掉（拒绝访问被 -ErrorAction 吞掉）。
# 没杀干净就整体提权重跑一遍，否则后面的「重启内核」全是空转，还会误报修复成功。
# 返回 -1 = 提权本身失败（UAC 被拒）；0 = 子进程修好了；其它 = 子进程的退出码（fix.log 已由它写好）。
function RelaunchElevated {
  try {
    $child = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -Verb RunAs -WindowStyle Hidden -PassThru -ErrorAction Stop -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File "' + $MyInvocation.MyCommand.Path + '" -Fix')
    if ($child) { $child.WaitForExit(180000) | Out-Null; return $child.ExitCode }
  } catch { W ('relaunch elevated failed: ' + $_.Exception.Message) }
  return -1
}
function Guards { return @(Get-CimInstance Win32_Process -Filter ("Name='wscript.exe'") | Where-Object { $_.CommandLine -like '*StartMihomo.vbs*' }) }
function StartGuard {
  if ((Guards).Count -eq 0) {
    Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + [IO.Path]::Combine($dir, 'StartMihomo.vbs') + '"') -WindowStyle Hidden
    return $true
  }
  return $false
}
function StartPanel {
  Get-CimInstance Win32_Process -Filter ("Name='node.exe'") | Where-Object { $_.CommandLine -like ('*' + [IO.Path]::Combine($panelDir, 'server.js') + '*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
  Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + [IO.Path]::Combine($panelDir, 'StartPanel.vbs') + '"') -WindowStyle Hidden
}
function StartTray { Start-Process -FilePath 'schtasks.exe' -ArgumentList '/Run', '/TN', 'DSH-MihomoTray' -WindowStyle Hidden }
function RescueNet {
  if (ProxyOnNow) { ProxyOff; W 'rescue: system proxy OFF so you keep internet' }
  if (-not (CoreAlive)) { TunOff; W 'rescue: dead core, TUN adapter disabled' }
}
function CheckConfig {
  if (-not (Test-Path $cfg)) { return $false }
  & $exe -t -d $dir -f $cfg 2>&1 | Out-Null
  if ($LASTEXITCODE -eq 0) { return $true }
  if (Test-Path $good) {
    Copy-Item $good $cfg -Force
    W 'config invalid -> restored lastgood'
    & $exe -t -d $dir -f $cfg 2>&1 | Out-Null
    return ($LASTEXITCODE -eq 0)
  }
  return $false
}
function WaitProxy($sec) {
  for ($i = 0; $i -lt $sec; $i++) { if (ProxyOk) { return $true }; Start-Sleep -Seconds 1 }
  return $false
}

# 杀完内核后的兜底：直接看事实，不看「守护进程还在不在」。
# 守护 wscript 可能早已 WScript.Quit（比如它看到端口被占就退出）或卡死在 Sleep，
# 进程对象还在、Guards().Count>0，但它再也不会拉内核了。原来 KillCores 之后只调
# StartGuard()，于是报一句 "watchdog already running" 就完事 —— 内核被杀、没人拉起，
# 代理全断（2026-12-09 那次自检误判就是这个链）。
# 判据统一为：10820 是否 LISTENING，或本目录内核进程是否存在。
function PortListen($port) {
  $lines = & netstat.exe -ano -p tcp 2>$null
  foreach ($ln in $lines) {
    if ($ln -match (':' + $port + '(\s|$)') -and ($ln -match 'LISTENING')) { return $true }
  }
  return $false
}
function CoreUp {
  if (PortListen 10820) { return $true }
  if ((CoresLeft).Count -gt 0) { return $true }
  return $false
}
function WaitCore($sec) {
  for ($i = 0; $i -lt $sec; $i++) {
    if (CoreUp) { return $true }
    Start-Sleep -Seconds 1
  }
  return $false
}
function ForceGuard {
  # 清掉僵死守护再起新的：StartMihomo.vbs 会无条件拉起内核并持续守护
  Guards | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
  Start-Sleep -Milliseconds 500
  Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + [IO.Path]::Combine($dir, 'StartMihomo.vbs') + '"') -WindowStyle Hidden
}
function EnsureCore {
  # 先给现有守护一个窗口（正常情况下几秒内内核就回来了，几乎零额外耗时）；
  # 没回来才判定守护失效，强制重启守护再等一次。
  if (WaitCore 12) { return $true }
  W 'core did not return in 12s -> force restart watchdog'
  ForceGuard
  if (WaitCore 20) { W 'core back after forced watchdog'; return $true }
  W 'core still down after forced watchdog'
  return $false
}

# 用户点了「完全退出」，托盘会在安装目录留下这个标记；自检自愈就别再把程序拉回来，
# 否则「完全退出」最多 5 分钟就被推翻（托盘、内核、系统代理全部复活）。
# -Fix / -Rescue 是用户自己点的按钮，照常执行；-Fix 修好后顺手把标记清掉。
$fq = [IO.Path]::Combine($dir, 'fully-quit.flag')
if (-not $Fix -and -not $Rescue -and (Test-Path $fq)) { exit 0 }

if ($Rescue) {
  ProxyOff
  TunOff
  SetStreak 0
  $ad = TunAdapter
  if ($ad -and $ad.Status -eq 'Up') {
    # Disable-NetAdapter 没有管理员权限会静默失败，原来这里照样报「已停用」，用户其实还断着网。
    W 'manual rescue: proxy off, but TUN adapter still up (needs admin)'
    F '系统代理已关闭；但 TUN 网卡没能停用（需要管理员权限，可能刚才没有提权）。如果还是上不了网，请右键本脚本「以管理员身份运行」再点一次，或在面板里关掉 TUN。'
  } else {
    W 'manual rescue: proxy and TUN off, direct internet'
    F '已切回直连：系统代理已关闭、TUN 网卡已停用，你现在可以正常上网。下次想用代理，点托盘「修复代理」即可。'
  }
  exit 0
}

if ($Fix) {
  Set-Content -Path $fixLog -Value '' -Encoding UTF8
  F '开始一键修复...'
  $before = @(Get-Process -Name 'mihomo-windows-amd64' -ErrorAction SilentlyContinue).Count
  F ('修复前：内核 ' + $before + ' 个 / 面板 ' + [int](PanelOk) + ' / 托盘 ' + [int](TrayUp) + ' / 代理 ' + [int](ProxyOk))
  KillCores
  Start-Sleep -Seconds 1
  if ((CoresLeft).Count -gt 0 -and -not (IsAdmin)) {
    W 'fix: old core survived (elevated) -> relaunch elevated'
    $code = RelaunchElevated
    if ($code -eq 0) { exit 0 }
    if ($code -lt 0) {
      Set-Content -Path $fixLog -Value '' -Encoding UTF8
      F '没能获得管理员权限来重启内核（可能取消了 UAC 弹窗）。开着 TUN 时必须提权才能重启内核。'
      ProxyOff
      exit 2
    }
    # 子进程已经跑完并把结果写进 fix.log 了，直接沿用，别再往下空转一遍
    exit $code
  }
  if (-not (CheckConfig)) { F '配置文件校验不通过，且没有可用备份（会尝试继续启动）' }
  TunOn
  StartGuard | Out-Null
  if (-not (PanelOk)) { StartPanel; Start-Sleep -Seconds 4 }
  # 杀完内核后主动确认它真回来了：守护僵死时 StartGuard 会因 Count>0 跳过，内核没人拉
  EnsureCore | Out-Null
  if (-not (TrayUp)) { StartTray; Start-Sleep -Seconds 3 }
  if (WaitProxy 40) {
    ProxyOnForce
    WantSave 1
    SetStreak 0
    Remove-Item $fq -Force -ErrorAction SilentlyContinue
    F '修复完成：代理可用（204），系统代理已打开。'
    W 'manual fix: ok'
    exit 0
  }
  ProxyOff
  TunOff
  SetStreak 0
  F '代理没能起来（常见原因：订阅节点全部失效、内核被安全软件拦截）。已自动关闭系统代理和 TUN，你现在可以直连上网。'
  W 'manual fix: failed, direct internet kept'
  exit 2
}

if ($Boot) {
  W 'boot: letting you online first'
  ProxyOff
  if (-not (CoreAlive)) { TunOff }
  if (-not (PanelOk)) { StartPanel; Start-Sleep -Seconds 3 }
  if (-not (TrayUp)) { StartTray; Start-Sleep -Seconds 2 }
  StartGuard | Out-Null
  if (WaitProxy 45) {
    if (WantOn) { ProxyOnForce; W 'boot: proxy ready, system proxy restored' } else { W 'boot: proxy ready, but you had it off' }
    SetStreak 0
    exit 0
  }
  W 'boot: proxy not ready, you keep direct internet'
  exit 0
}

# ---------- 默认模式：每 5 分钟自检 ----------
$ok = ProxyOk
if (-not $ok) { Start-Sleep -Seconds 12; $ok = ProxyOk }
$p = [int](PanelOk)
$tray = TrayUp
if (-not $tray) {
  W 'tray down -> start tray'
  StartTray
  for ($i = 0; $i -lt 10 -and -not $tray; $i++) { Start-Sleep -Milliseconds 700; $tray = TrayUp }
  W ('tray started=' + [int]$tray)
}
if ($ok) {
  $st = PanelStatus
  if ($p -eq 1 -and $st -and ($st.PSObject.Properties.Name -contains 'proxyOn')) { WantSave ([int][bool]$st.proxyOn) }
  # 只有用户本来就在用 TUN 才把它打开：否则「一键恢复上网」把 TUN 关掉之后
  # 自检会在 5 分钟内又把它打开，auto-route 路由回死网卡，等于全网黑洞。
  if (CoreAlive -and (TunWanted)) { TunOn }
  SetStreak 0
  W ('ok proxy=204 panel=' + $p + ' tray=' + [int]$tray)
  exit 0
}
W ('bad proxy=204-miss panel=' + $p + ' tray=' + [int]$tray)
$fails = (Streak) + 1
SetStreak $fails
$direct = DirectOk
if ($direct) { W 'direct internet ok' } else { W 'direct internet also failing (cable/router?)' }
RescueNet

if ($direct -and $CoreAlive -and $fails -lt 3) {
  W ('proxy fail streak=' + $fails + ', net rescued, core left alone')
  exit 0
}

W ('streak=' + $fails + ' -> restart core')
KillCores
Start-Sleep -Seconds 1
if (TunWanted) { TunOn }
if (-not (CheckConfig)) { W 'config check failed' }
if (StartGuard) { W 'started watchdog' } else { W ('watchdog already running: ' + (Guards).Count) }
if (-not (PanelOk)) { StartPanel; Start-Sleep -Seconds 4 }
# 关键兜底：上面那句 "watchdog already running" 可能是僵死守护（进程在、不再拉内核）。
# EnsureCore 直接查 10820/内核进程，没回来就清掉僵死守护强制拉起，杜绝「杀完没人拉」。
EnsureCore | Out-Null

if (WaitProxy 30) {
  if (WantOn) { ProxyOnForce; W 'recovered: proxy 204, system proxy restored' } else { W 'recovered: proxy 204, but you had system proxy off' }
  SetStreak 0
} else {
  W 'still bad; direct internet kept (proxy off)'
}
