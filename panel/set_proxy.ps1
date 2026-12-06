param([int]$On = 1)
$ErrorActionPreference = 'Stop'
# 稳健定位安装根目录：本脚本可能被放在根目录或 panel 子目录
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (Test-Path (Join-Path $here 'server.js')) { $root = Split-Path -Parent $here } else { $root = $here }
$bk = Join-Path $root 'proxy_orig.json'
$k = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
$ours = '127.0.0.1:10820'
function GetV([string]$n) {
  try { $p = Get-ItemProperty -Path $k -Name $n -ErrorAction SilentlyContinue; if ($p -eq $null) { return '' }; return [string]$p.$n } catch { return '' }
}
try {
  if ($On -eq 1) {
    if (-not (Test-Path $bk)) {
      $o = [ordered]@{ proxyEnable = (GetV 'ProxyEnable'); proxyServer = (GetV 'ProxyServer'); autoConfigURL = (GetV 'AutoConfigURL'); autoDetect = (GetV 'AutoDetect') }
      ($o | ConvertTo-Json) | Set-Content -Path $bk -Encoding UTF8
      if (-not (Test-Path $bk)) { throw '备份原代理设置失败，已取消开启，避免无法还原' }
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
          if ($o.proxyServer -ne '') { Set-ItemProperty -Path $k -Name ProxyServer -Value $o.proxyServer } else { Remove-ItemProperty -Path $k -Name ProxyServer -ErrorAction SilentlyContinue }
          if ($o.autoConfigURL -ne '') { Set-ItemProperty -Path $k -Name AutoConfigURL -Value $o.autoConfigURL } else { Remove-ItemProperty -Path $k -Name AutoConfigURL -ErrorAction SilentlyContinue }
          Set-ItemProperty -Path $k -Name ProxyEnable -Value ([int]($o.proxyEnable))
          if ($o.autoDetect) { Set-ItemProperty -Path $k -Name AutoDetect -Value $o.autoDetect }
          $restored = $true
        }
      }
    }
    if (-not $restored) {
      Set-ItemProperty -Path $k -Name ProxyEnable -Value 0
      Remove-ItemProperty -Path $k -Name ProxyServer -ErrorAction SilentlyContinue
      Remove-ItemProperty -Path $k -Name AutoConfigURL -ErrorAction SilentlyContinue
    }
    Remove-Item -Path $bk -Force -ErrorAction SilentlyContinue
  }
  Add-Type -Namespace W -Name I -MemberDefinition '[DllImport("wininet.dll")] public static extern bool InternetSetOption(IntPtr h,int o,IntPtr b,int l);'
  [W.I]::InternetSetOption([IntPtr]::Zero,39,[IntPtr]::Zero,0) | Out-Null
  [W.I]::InternetSetOption([IntPtr]::Zero,37,[IntPtr]::Zero,0) | Out-Null
  Write-Output ('proxy=' + $On)
} catch {
  Write-Output ('ERROR: ' + $_.Exception.Message)
  exit 1
}
