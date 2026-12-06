param([string]$Dir = '')
$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($Dir) { $dst = $Dir } else { $dst = Join-Path $env:LOCALAPPDATA 'Falcon' }
$panelSrc = Join-Path $src 'panel'
$panelDst = Join-Path $dst 'panel'

Write-Host ''
Write-Host '=== 游隼 Falcon 安装 ===' -ForegroundColor Cyan
Write-Host ('安装目录：' + $dst)

if (Get-Process -Name 'Falcon' -ErrorAction SilentlyContinue) {
  Write-Host '游隼正在运行。请先到右下角托盘图标右键 → 退出，再重新运行安装。' -ForegroundColor Yellow
  Read-Host '按回车关闭'
  exit 1
}

New-Item -ItemType Directory -Force -Path $dst | Out-Null
New-Item -ItemType Directory -Force -Path $panelDst | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $dst 'logs') | Out-Null

# 只覆盖程序文件，保留用户的配置和节点（旧版本升级不丢数据）
$rootFiles = @('Falcon.exe', 'node.exe', 'StartMihomo.vbs', '_restart_core.ps1', 'fix_proxy.bat', '使用说明.txt')
foreach ($f in $rootFiles) {
  $p = Join-Path $src $f
  if (Test-Path $p) { Copy-Item $p $dst -Force }
}
$keep = @('nodes.json', 'state.json', 'subs.json', 'sub.json', 'results.json', 'token.txt', 'secret.txt', 'server.log', 'server.log.1', 'desk.log')
Get-ChildItem $panelSrc -File | Where-Object { $keep -notcontains $_.Name } | ForEach-Object {
  Copy-Item $_.FullName $panelDst -Force
}

# 内核（mihomo 本体）没带的话，自动从 GitHub 下载
$core = Join-Path $dst 'mihomo-windows-amd64.exe'
if (-not (Test-Path $core)) {
  Write-Host '第一次安装：正在下载代理内核（约 15 MB）…'
  try {
    $api = 'https://api.github.com/repos/MetaCubeX/mihomo/releases/latest'
    $proxy = ''
    $ie = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' -ErrorAction SilentlyContinue
    if ($ie -and $ie.ProxyEnable -eq 1 -and $ie.ProxyServer) {
      $proxy = $ie.ProxyServer
      if ($proxy -notlike 'http*') { $proxy = 'http://' + $proxy }
    }
    $rel = $null
    try { $rel = Invoke-RestMethod -Uri $api -TimeoutSec 40 -Headers @{ 'User-Agent' = 'FalconInstaller' } } catch {
      if ($proxy) { $rel = Invoke-RestMethod -Uri $api -TimeoutSec 40 -Headers @{ 'User-Agent' = 'FalconInstaller' } -Proxy $proxy } else { throw }
    }
    $asset = $rel.assets | Where-Object { $_.name -like 'mihomo-windows-amd64-*.zip' } | Select-Object -First 1
    if (-not $asset) { throw '没找到 Windows 内核文件' }
    $tmp = Join-Path $env:TEMP ('falcon-core-' + [guid]::NewGuid().ToString('N') + '.zip')
    try { Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $tmp -TimeoutSec 300 -UseBasicParsing } catch {
      if (-not $proxy) { throw }
      Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $tmp -TimeoutSec 300 -UseBasicParsing -Proxy $proxy
    }
    $unz = Join-Path $env:TEMP ('falcon-core-' + [guid]::NewGuid().ToString('N'))
    Expand-Archive -Path $tmp -DestinationPath $unz -Force
    $exe = Get-ChildItem $unz -Filter 'mihomo*.exe' -Recurse | Select-Object -First 1
    if (-not $exe) { throw '解压后没找到 exe' }
    Copy-Item $exe.FullName $core -Force
    Remove-Item $tmp, $unz -Recurse -Force
    Write-Host ('内核已就位：' + $core)
  } catch {
    Write-Host ''
    Write-Host '内核下载失败（可能是网络问题）。不影响安装，但要手动补一个文件：' -ForegroundColor Yellow
    Write-Host '  1. 用浏览器打开 https://github.com/MetaCubeX/mihomo/releases/latest'
    Write-Host '  2. 下载名字带 windows-amd64 的 zip，解压'
    Write-Host ('  3. 把里面的 exe 改名为 mihomo-windows-amd64.exe，放进 ' + $dst)
    Write-Host '  4. 再重新运行一次本安装脚本'
    Write-Host ''
  }
}

# 开机自启：后台面板 + 托盘
$trg = New-ScheduledTaskTrigger -AtLogOn
$panelAct = New-ScheduledTaskAction -Execute 'wscript.exe' -Argument ('"' + (Join-Path $panelDst 'StartPanel.vbs') + '"') -WorkingDirectory $panelDst
$coreAct = New-ScheduledTaskAction -Execute 'wscript.exe' -Argument ('"' + (Join-Path $dst 'StartMihomo.vbs') + '"') -WorkingDirectory $dst
$trayAct = New-ScheduledTaskAction -Execute (Join-Path $dst 'Falcon.exe') -WorkingDirectory $dst
try {
  Register-ScheduledTask -TaskName 'DSH-MihomoPanel' -Action $panelAct -Trigger $trg -RunLevel Highest -Force | Out-Null
  Register-ScheduledTask -TaskName 'DSH-MihomoCore' -Action $coreAct -Trigger $trg -RunLevel Highest -Force | Out-Null
  Register-ScheduledTask -TaskName 'DSH-MihomoTray' -Action $trayAct -Trigger $trg -RunLevel Highest -Force | Out-Null
} catch {
  Register-ScheduledTask -TaskName 'DSH-MihomoPanel' -Action $panelAct -Trigger $trg -Force | Out-Null
  Register-ScheduledTask -TaskName 'DSH-MihomoCore' -Action $coreAct -Trigger $trg -Force | Out-Null
  Register-ScheduledTask -TaskName 'DSH-MihomoTray' -Action $trayAct -Trigger $trg -Force | Out-Null
}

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
if (Test-Path (Join-Path $dst 'mihomo-windows-amd64.exe')) {
  Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + (Join-Path $dst 'StartMihomo.vbs') + '"')
  Start-Sleep -Seconds 2
}
Start-Process -FilePath (Join-Path $dst 'Falcon.exe')

Write-Host ''
Write-Host '装好了。' -ForegroundColor Green
Write-Host '右下角会看到绿色小圆点，就是它在工作。'
Write-Host '第一次用：右键托盘图标 → 打开面板 → 在「订阅」里粘贴你的订阅地址 → 保存。'
Write-Host ''
Read-Host '按回车关闭窗口'
