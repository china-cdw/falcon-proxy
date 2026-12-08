$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $src 'dist'
$stage = Join-Path $out 'Falcon-win64'

Write-Host '1/5 编译 Falcon.exe'
& (Join-Path $src 'panel\build.ps1')

Write-Host '2/5 准备目录'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'panel') | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'logs') | Out-Null

Write-Host '3/5 复制运行文件'
# 根目录：程序本体 + 绿色版入口 + 全部辅助脚本 + 许可与说明
$rootFiles = @(
  'Falcon.exe', 'node.exe', 'mihomo-windows-amd64.exe',
  'StartMihomo.vbs', '_restart_core.ps1', 'fix_proxy.bat',
  'healthcheck.ps1', 'install_health.ps1', 'set_proxy.ps1',
  'install.ps1', 'uninstall.ps1', '一键启动.vbs', '一键停止.vbs',
  'LICENSE', 'THIRD_PARTY_NOTICES.txt', '使用说明.txt'
)
foreach ($f in $rootFiles) {
  $p = Join-Path $src $f
  if (Test-Path $p) { Copy-Item $p $stage -Force } else { Write-Host ('  缺 ' + $f + '（跳过）') -ForegroundColor Yellow }
}
# Falcon.exe 由 build.ps1 生成在 panel 下，需要复制到根目录
$built = Join-Path $src 'panel\Falcon.exe'
if (Test-Path $built) { Copy-Item $built (Join-Path $stage 'Falcon.exe') -Force }

# panel 目录：只放运行必需文件，绝不打包用户数据
$only = @('server.js', 'index.html', 'StartPanel.vbs', 'app.manifest', 'rules.json', 'install_task.ps1', 'install_tray.ps1', 'set_proxy.ps1', 'falcon.ico')
Get-ChildItem (Join-Path $src 'panel') -File | Where-Object { $only -contains $_.Name } | ForEach-Object {
  Copy-Item $_.FullName (Join-Path $stage 'panel') -Force
}
# set_proxy.ps1 根目录已放；server.js 调用路径为 panel\set_proxy.ps1，这里再放一份
if (Test-Path (Join-Path $src 'set_proxy.ps1')) { Copy-Item (Join-Path $src 'set_proxy.ps1') (Join-Path $stage 'panel\set_proxy.ps1') -Force }

Write-Host '4/5 自检关键文件'
$must = @('Falcon.exe', 'node.exe', 'mihomo-windows-amd64.exe', 'set_proxy.ps1', '一键启动.vbs', '一键停止.vbs', 'StartMihomo.vbs', '_restart_core.ps1', 'healthcheck.ps1', 'LICENSE', 'THIRD_PARTY_NOTICES.txt', '使用说明.txt', 'panel\server.js', 'panel\index.html', 'panel\StartPanel.vbs', 'panel\set_proxy.ps1', 'panel\app.manifest', 'panel\falcon.ico')
$missing = @()
foreach ($f in $must) { if (-not (Test-Path (Join-Path $stage $f))) { $missing += $f } }
if ($missing.Count) { throw ('打包自检失败，缺少：' + ($missing -join ', ')) }
# 两份 set_proxy.ps1 必须一致，否则安装模式会用回旧版（备份路径写死）
$h1 = (Get-FileHash (Join-Path $stage 'set_proxy.ps1') -Algorithm SHA256).Hash
$h2 = (Get-FileHash (Join-Path $stage 'panel\set_proxy.ps1') -Algorithm SHA256).Hash
if ($h1 -ne $h2) { throw '根目录与 panel 下的 set_proxy.ps1 不一致' }
Write-Host '  关键文件齐全，两份 set_proxy.ps1 一致' -ForegroundColor Green

Write-Host '5/5 打包'
$zip = Join-Path $out 'Falcon-green-win64.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
# 用 Python zipfile 打包：tar 在中文 locale 下会把中文文件名写成乱码
$py = Get-Command python -ErrorAction SilentlyContinue
if ($py) {
  $pyExe = $py.Source
} else {
  $pyExe = (Get-Command py -ErrorAction SilentlyContinue).Source
}
if ($pyExe) {
  $arc = ($stage | Split-Path -Leaf)
  # 路径经 argv 传入，避免路径含引号破坏 Python 源码；Python 侧全用单引号，避免被 PowerShell 剥掉
  $pyCode = 'import sys,zipfile,os;base=sys.argv[1];out=sys.argv[2];src=sys.argv[3];z=zipfile.ZipFile(out,''w'',zipfile.ZIP_DEFLATED,compresslevel=6);[z.write(os.path.join(r,f),os.path.relpath(os.path.join(r,f),base)) for r,d,fs in os.walk(src) for f in fs];z.close()'
  & $pyExe -c $pyCode (Split-Path $stage -Parent) $zip $stage
} else {
  Compress-Archive -Path $stage -DestinationPath $zip -Force
}
$mb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host ('完成：' + $zip + '（' + $mb + ' MB）') -ForegroundColor Green
