param([string]$Dir = '')
$ErrorActionPreference = 'SilentlyContinue'
if ($Dir) { $dst = $Dir } else { $dst = Join-Path $env:LOCALAPPDATA 'Falcon' }
Write-Host ''
Write-Host '=== 卸载游隼 Falcon ===' -ForegroundColor Cyan
Write-Host ('安装目录：' + $dst)

foreach ($t in 'DSH-MihomoPanel', 'DSH-MihomoCore', 'DSH-MihomoTray') {
  Stop-ScheduledTask -TaskName $t
  Unregister-ScheduledTask -TaskName $t -Confirm:$false
}
foreach ($port in 10830, 10821, 10820) {
  $c = Get-NetTCPConnection -LocalPort $port -State Listen | Select-Object -First 1
  if ($c) { Stop-Process -Id $c.OwningProcess -Force }
}
Get-Process -Name 'Falcon', 'mihomo-windows-amd64' | Stop-Process -Force
Remove-Item (Join-Path ([Environment]::GetFolderPath('Desktop')) '游隼 Falcon.lnk') -Force
Get-CimInstance Win32_Process -Filter "Name='wscript.exe'" | Where-Object { $_.CommandLine -like ('*' + $dst + '*') } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }

$keepRoot = @('config.yaml')
$keepPanel = @('nodes.json', 'state.json', 'subs.json', 'sub.json', 'results.json', 'token.txt', 'secret.txt')
if ((Test-Path $dst) -and (Test-Path (Join-Path $dst 'config.yaml'))) {
  $ans = Read-Host '要保留节点和订阅配置吗？(Y 保留 / N 全删)'
  if ($ans -eq 'Y') {
    Get-ChildItem $dst -Force | Where-Object { $keepRoot -notcontains $_.Name -and $_.Name -ne 'panel' } | Remove-Item -Recurse -Force
    Get-ChildItem (Join-Path $dst 'panel') -Force | Where-Object { $keepPanel -notcontains $_.Name } | Remove-Item -Recurse -Force
    Write-Host ('程序和自启已删除，配置保留在 ' + $dst) -ForegroundColor Green
  } else {
    Remove-Item $dst -Recurse -Force
    Write-Host '已全部删除。' -ForegroundColor Green
  }
} else {
  Remove-Item $dst -Recurse -Force
  Write-Host '已全部删除。' -ForegroundColor Green
}
Write-Host ''
Read-Host '按回车关闭'
