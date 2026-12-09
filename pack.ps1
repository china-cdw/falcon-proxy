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

# metacubexd 外部面板静态资源：config 里 external-ui: ui 按内核工作目录解析，
# 必须整目录放到根目录，缺了它面板就是空白页。
$uiSrc = Join-Path $src 'ui'
if (Test-Path (Join-Path $uiSrc 'index.html')) {
  Copy-Item $uiSrc (Join-Path $stage 'ui') -Recurse -Force
} else {
  throw '缺少 ui\index.html，无法打包外部面板资源'
}

# panel 目录：只放运行必需文件，绝不打包用户数据
$only = @('server.js', 'index.html', 'StartPanel.vbs', 'app.manifest', 'rules.json', 'install_task.ps1', 'install_tray.ps1', 'falcon.ico')
Get-ChildItem (Join-Path $src 'panel') -File | Where-Object { $only -contains $_.Name } | ForEach-Object {
  Copy-Item $_.FullName (Join-Path $stage 'panel') -Force
}
# set_proxy.ps1 只放根目录一份：panel 下曾经还有一份副本，两份改一份就不同步，
# server.js 跑到旧副本把用户的代理绕过列表永久冲掉。现在 server.js 也统一调根目录那份。

Write-Host '4/5 自检关键文件'
$must = @('Falcon.exe', 'node.exe', 'mihomo-windows-amd64.exe', 'set_proxy.ps1', '一键启动.vbs', '一键停止.vbs', 'StartMihomo.vbs', '_restart_core.ps1', 'healthcheck.ps1', 'LICENSE', 'THIRD_PARTY_NOTICES.txt', '使用说明.txt', 'panel\server.js', 'panel\index.html', 'panel\StartPanel.vbs', 'panel\app.manifest', 'panel\falcon.ico', 'ui\index.html')
$missing = @()
foreach ($f in $must) { if (-not (Test-Path (Join-Path $stage $f))) { $missing += $f } }
if ($missing.Count) { throw ('打包自检失败，缺少：' + ($missing -join ', ')) }
# 只保留一份 set_proxy.ps1：panel 下那份是旧副本，改一处漏一处，
# server.js 跑到旧版会把用户的代理绕过列表永久冲掉。出现第二份就说明又分叉了。
if (Test-Path (Join-Path $stage 'panel\set_proxy.ps1')) { throw 'panel\\set_proxy.ps1 不该再被打包（与根目录重复，会导致版本分叉）' }
Write-Host '  关键文件齐全，set_proxy.ps1 只有根目录一份' -ForegroundColor Green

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
