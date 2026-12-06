$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $src 'dist'
$stage = Join-Path $out 'Falcon-win64'
Write-Host '1/4 编译 Falcon.exe'
& (Join-Path $src 'panel\build.ps1')
Write-Host '2/4 准备文件'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $stage 'panel') | Out-Null
Copy-Item (Join-Path $src 'panel\Falcon.exe') $stage -Force
foreach ($f in 'StartMihomo.vbs', '_restart_core.ps1', 'fix_proxy.bat', 'install.ps1', 'uninstall.ps1', '使用说明.txt', 'node.exe') {
  $p = Join-Path $src $f
  if (Test-Path $p) { Copy-Item $p $stage -Force } else { Write-Host ('  缺 ' + $f + '（跳过）') }
}
$only = @('server.js', 'index.html', 'StartPanel.vbs', 'app.manifest', 'rules.json', 'Falcon.exe')
Get-ChildItem (Join-Path $src 'panel') -File | Where-Object { $only -contains $_.Name } | ForEach-Object { Copy-Item $_.FullName (Join-Path $stage 'panel') -Force }
Write-Host '3/4 打包'
$zip = Join-Path $out 'Falcon-win64.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
Push-Location $out
tar -a -c -f $zip 'Falcon-win64'
Pop-Location
$mb = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host ('4/4 完成：' + $zip + '（' + $mb + ' MB）') -ForegroundColor Green
