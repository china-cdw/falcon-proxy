param([switch]$Elevated, [switch]$KillOnly)
$ErrorActionPreference = 'SilentlyContinue'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = Join-Path $dir 'logs\heal.log'
if (-not (Test-Path (Split-Path $log))) { New-Item -ItemType Directory -Force -Path (Split-Path $log) | Out-Null }
function W($m) { "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $m" | Add-Content -Path $log -Encoding UTF8 }
$exe = Join-Path $dir 'mihomo-windows-amd64.exe'
$cfg = Join-Path $dir 'config.yaml'
if (-not (Test-Path $exe)) { W 'core exe missing'; exit 1 }
if (-not $KillOnly -and -not (Test-Path $cfg)) { W 'config missing'; exit 1 }
function IsAdmin {
  try { return ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) } catch { return $false }
}
function CorePids {
  return @(Get-CimInstance Win32_Process -Filter "Name='mihomo-windows-amd64.exe'" | Where-Object { $_.CommandLine -like ('*' + $dir + '*') })
}
if (-not $KillOnly) {
  # 配置校验失败则回滚到 lastgood
  & $exe -t -d $dir -f $cfg 2>&1 | Out-Null
  if ($LASTEXITCODE -ne 0 -and (Test-Path ($cfg + '.lastgood'))) {
    W 'config invalid -> restore lastgood'
    Copy-Item ($cfg + '.lastgood') $cfg -Force
  }
}
# 停掉本目录下的旧内核
CorePids | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Seconds 1
# 开着 TUN 时内核是提权启动的，普通权限杀不掉它，而上面的 Stop-Process 又把「拒绝访问」
# 吞掉了 —— 于是旧内核带着 TUN 继续跑，新看门狗发现端口被占直接退出，脚本还报「core up」。
# 没杀干净就整体提权重来一遍（会弹一次 UAC）。
if (-not $Elevated -and -not (IsAdmin) -and (CorePids).Count -gt 0) {
  W 'old core survived (elevated) -> relaunch elevated'
  $forward = '-NoProfile -ExecutionPolicy Bypass -File "' + $MyInvocation.MyCommand.Path + '" -Elevated'
  if ($KillOnly) { $forward += ' -KillOnly' }
  try {
    $child = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -Verb RunAs -WindowStyle Hidden -PassThru -ErrorAction Stop -ArgumentList $forward
    if ($child) { $child.WaitForExit(90000) | Out-Null; exit $child.ExitCode }
  } catch { W ('relaunch elevated failed: ' + $_.Exception.Message) }
  exit 2
}
if ($KillOnly) {
  if ((CorePids).Count -gt 0) { W 'killonly: core still running'; exit 3 }
  W 'killonly done'; exit 0
}
if ($Elevated) {
  # TUN 需要管理员权限创建虚拟网卡：只提权内核进程本身，弹一次 UAC
  W 'restart_core begin (elevated)'
  try {
    Start-Process -FilePath $exe -ArgumentList ('-d "' + $dir + '" -f "' + $cfg + '"') -Verb RunAs -WindowStyle Hidden -ErrorAction Stop
  } catch {
    W ('elevated start failed: ' + $_.Exception.Message)
    exit 2
  }
} else {
  W 'restart_core begin'
  Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $dir 'StartMihomo.vbs') + '"') -WindowStyle Hidden
}
$up = $false
for ($i = 0; $i -lt 12; $i++) {
  Start-Sleep -Seconds 2
  $p = CorePids | Select-Object -First 1
  if ($p) { $up = $true; break }
}
if (-not $up) { W 'core still down after 24s'; exit 3 } else { W ('core up pid=' + $p.ProcessId) }
W 'restart_core end'
exit 0
