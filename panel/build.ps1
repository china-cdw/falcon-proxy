$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
Get-Process -Name Falcon -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 700
Push-Location $here
& $csc /nologo /target:winexe /out:Falcon.exe /win32manifest:app.manifest /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll App.cs Tray.cs
if ($LASTEXITCODE -ne 0) { Pop-Location; throw "编译失败，退出码 $LASTEXITCODE" }
Pop-Location
Write-Host "编译完成：$here\Falcon.exe"
