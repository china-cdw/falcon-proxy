$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
# remember whether the tray app was running: rebuild must not silently kill it
$wasRunning = @(Get-Process -Name Falcon -ErrorAction SilentlyContinue).Count -gt 0
Get-Process -Name Falcon -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 700
Push-Location $here
& $csc /nologo /codepage:65001 /target:winexe /out:Falcon.exe /win32icon:falcon.ico /win32manifest:app.manifest /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll App.cs Tray.cs
if ($LASTEXITCODE -ne 0) { Pop-Location; throw "build failed, exit $LASTEXITCODE" }
Pop-Location
Write-Host "built: $here\Falcon.exe"
if ($wasRunning) {
    Start-Process -FilePath (Join-Path $here 'Falcon.exe') -WorkingDirectory (Split-Path -Parent $here)
    Write-Host 'tray restarted'
}