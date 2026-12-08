$ErrorActionPreference='Stop'
$dir='D:\Tools\falcon-proxy\panel\_icon'
$csc='C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:exe /out:"$dir\MakeIcon.exe" /r:System.Drawing.dll "$dir\MakeIcon.cs"
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
& "$dir\MakeIcon.exe" $dir
Get-ChildItem $dir | ForEach-Object { Write-Output ($_.Name + ' ' + $_.Length) }