$ErrorActionPreference = 'SilentlyContinue'
$dst = Join-Path $env:LOCALAPPDATA 'Falcon'
Write-Host '正在卸载游隼 Falcon…'
foreach ($t in 'DSH-MihomoPanel', 'DSH-MihomoTray') { Stop-ScheduledTask -TaskName $t; Unregister-ScheduledTask -TaskName $t -Confirm:$false }
foreach ($port in 10830, 10821, 10820) {
  $c = Get-NetTCPConnection -LocalPort $port -State Listen | Select-Object -First 1
  if ($c) { Stop-Process -Id $c.OwningProcess -Force }
}
Get-Process -Name 'Falcon', 'mihomo-windows-amd64' | Stop-Process -Force
Remove-Item (Join-Path ([Environment]::GetFolderPath('Desktop')) '游隼 Falcon.lnk') -Force
if (Test-Path (Join-Path $dst 'config.yaml')) {
  $keep = Read-Host '要保留节点和订阅配置吗？(Y 保留 / N 全删)'
  if ($keep -eq 'Y') {
    Remove-Item $dst -Recurse -Force -Exclude 'config.yaml', 'panel'
    Remove-Item (Join-Path $dst 'panel') -Recurse -Force -Exclude 'nodes.json', 'state.json', 'subs.json', 'token.txt', 'secret.txt'
    Write-Host ('配置留在 ' + $dst)
  } else {
    Remove-Item $dst -Recurse -Force
  }
} else {
  Remove-Item $dst -Recurse -Force
}
Read-Host '卸载完成，按回车关闭'
