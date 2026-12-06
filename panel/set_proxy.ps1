param([int]$On = 1)
$ErrorActionPreference = 'SilentlyContinue'
$k = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
$bk = 'D:\Tools\mihomo\proxy_orig.json'
$ours = '127.0.0.1:10820'
function GetV([string]$n) { $p = Get-ItemProperty -Path $k -Name $n; if ($p -eq $null) { return '' } ; return [string]$p.$n }
if ($On -eq 1) {
  if (-not (Test-Path $bk)) {
    $o = [ordered]@{ proxyEnable = (GetV 'ProxyEnable'); proxyServer = (GetV 'ProxyServer'); autoConfigURL = (GetV 'AutoConfigURL'); autoDetect = (GetV 'AutoDetect') }
    ($o | ConvertTo-Json) | Set-Content -Path $bk -Encoding UTF8
  }
  Set-ItemProperty -Path $k -Name ProxyEnable -Value 1
  Set-ItemProperty -Path $k -Name ProxyServer -Value $ours
} else {
  $restored = $false
  if (Test-Path $bk) {
    try { $o = Get-Content -Path $bk -Raw | ConvertFrom-Json } catch { $o = $null }
    if ($o -ne $null) {
      $other = ($o.autoConfigURL -ne '') -or (($o.proxyServer -ne '') -and ($o.proxyServer -ne $ours))
      if ($other) {
        if ($o.proxyServer -ne '') { Set-ItemProperty -Path $k -Name ProxyServer -Value $o.proxyServer }
        if ($o.autoConfigURL -ne '') { Set-ItemProperty -Path $k -Name AutoConfigURL -Value $o.autoConfigURL }
        if ($o.proxyEnable -eq '1') { Set-ItemProperty -Path $k -Name ProxyEnable -Value 1 } else { Set-ItemProperty -Path $k -Name ProxyEnable -Value 0 }
        $restored = $true
      }
    }
  }
  if (-not $restored) {
    Set-ItemProperty -Path $k -Name ProxyEnable -Value 0
    Remove-ItemProperty -Path $k -Name AutoConfigURL
  }
  Remove-Item -Path $bk -Force
}
Add-Type -Namespace W -Name I -MemberDefinition '[DllImport("wininet.dll")] public static extern bool InternetSetOption(IntPtr h,int o,IntPtr b,int l);'
[W.I]::InternetSetOption([IntPtr]::Zero,39,[IntPtr]::Zero,0) | Out-Null
[W.I]::InternetSetOption([IntPtr]::Zero,37,[IntPtr]::Zero,0) | Out-Null
Write-Output ('proxy=' + $On)
