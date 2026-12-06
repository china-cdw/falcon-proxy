$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
Stop-Process -Name Falcon -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 700
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe `
  /out:Falcon.exe /win32manifest:app.manifest `
  /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
  App.cs Tray.cs
if ($LASTEXITCODE -ne 0) { throw "编译失败" }
Get-Item Falcon.exe | Select-Object Name, Length, LastWriteTime | Format-List
