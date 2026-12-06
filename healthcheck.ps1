$ErrorActionPreference = 'SilentlyContinue'
# 稳健定位安装根目录：本脚本位于根目录；若被放到 panel 子目录则自动上溯一层
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not (Test-Path (Join-Path $dir 'mihomo-windows-amd64.exe'))) {
  $up = Split-Path -Parent $dir
  if (Test-Path (Join-Path $up 'mihomo-windows-amd64.exe')) { $dir = $up }
}
$log = Join-Path $dir 'logs\health.log'
$cfg = Join-Path $dir 'config.yaml'
$good = $cfg + '.lastgood'
$exe = Join-Path $dir 'mihomo-windows-amd64.exe'
function W($m) { "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $m" | Add-Content -Path $log -Encoding UTF8 }
function Code($url, $proxy) {
  $a = @('-s', '-o', 'NUL', '-w', '%{http_code}', '--max-time', '8', '--noproxy', '*')
  if ($proxy) { $a += '-x'; $a += $proxy }
  $a += $url
  $c = & curl.exe @a
  return ("$c").Trim()
}
function ProxyOk { return ((Code 'https://cp.cloudflare.com/generate_204' 'http://127.0.0.1:10820') -eq '204') }
function PanelOk { return ((Code 'http://127.0.0.1:10830/api/status' $null) -eq '200') }

$ok = ProxyOk
if (-not $ok) { Start-Sleep -Seconds 15; $ok = ProxyOk }
$p = PanelOk
if ($ok -and $p) { W 'ok proxy=204 panel=200'; exit 0 }
W ("bad proxy=" + $ok + " panel=" + $p)

# 配置坏了先回滚，再重启；一次性失败不当真，已等过 15 秒复测
$core = Get-Process -Name 'mihomo-windows-amd64' -ErrorAction SilentlyContinue
if (-not $core) {
  & $exe -t -d $dir -f $cfg 2>&1 | Out-Null
  if ($LASTEXITCODE -ne 0 -and (Test-Path $good)) {
    W 'core down and config invalid -> restore lastgood'
    Copy-Item $good $cfg -Force
  }
}

# 只重启本项目的内核，不误杀同名进程
Get-CimInstance Win32_Process -Filter "Name='mihomo-windows-amd64.exe'" | Where-Object { $_.CommandLine -like ('*' + $dir + '*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep -Seconds 1
Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $dir 'StartMihomo.vbs') + '"') -WindowStyle Hidden

if (-not (PanelOk)) {
  W 'panel down -> restart panel'
  $panelDir = Join-Path $dir 'panel'
  Get-CimInstance Win32_Process -Filter "Name='node.exe'" | Where-Object { $_.CommandLine -like ('*' + (Join-Path $panelDir 'server.js') + '*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
  Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $panelDir 'StartPanel.vbs') + '"') -WindowStyle Hidden
}

Start-Sleep -Seconds 8
if (ProxyOk) { W 'recovered' } else { W 'still bad' }
