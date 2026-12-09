param([int]$On = 1)
$ErrorActionPreference = 'Stop'
# 稳健定位安装根目录：本脚本可能被放在根目录或 panel 子目录
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (Test-Path (Join-Path $here 'server.js')) { $root = Split-Path -Parent $here } else { $root = $here }
$bk = Join-Path $root 'proxy_orig.json'
$k = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings'
$ours = '127.0.0.1:10820'
# 开代理时写进 ProxyOverride 的那条硬编码列表，关代理时要能认出并撤掉
$oursList = 'localhost;127.*;10.*;192.168.*;<local>'
function GetV([string]$n) {
  try { $p = Get-ItemProperty -Path $k -Name $n -ErrorAction SilentlyContinue; if ($p -eq $null) { return '' }; return [string]$p.$n } catch { return '' }
}
try {
  if ($On -eq 1) {
    if (-not (Test-Path $bk)) {
      $o = [ordered]@{ proxyEnable = (GetV 'ProxyEnable'); proxyServer = (GetV 'ProxyServer'); autoConfigURL = (GetV 'AutoConfigURL'); autoDetect = (GetV 'AutoDetect'); proxyOverride = (GetV 'ProxyOverride') }
      ($o | ConvertTo-Json) | Set-Content -Path $bk -Encoding UTF8
      if (-not (Test-Path $bk)) { throw '备份原代理设置失败，已取消开启，避免无法还原' }
    }
    Set-ItemProperty -Path $k -Name ProxyEnable -Value 1
    Set-ItemProperty -Path $k -Name ProxyServer -Value $ours
    # 绕过列表：本机和内网段必须直连，否则局域网内的东西会绕一圈代理。
    # 用户原本的列表已经在上面备份进 proxy_orig.json，关代理时会还原。
    Set-ItemProperty -Path $k -Name ProxyOverride -Value $oursList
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
        # 绕过列表要独立于 $other 还原：$other 为假时（用户原本既没有代理服务器也没有 PAC，
        # 家庭用户最常见）上面那个分支整个跳过，绕过列表就一直是游隼硬编码的那条，
        # 而备份紧接着被删掉，用户自己的内网 OA / 银行客户端列表再也找不回来。
        if ($o.PSObject.Properties.Name -contains 'proxyOverride') {
          if ($o.proxyOverride -ne '') { Set-ItemProperty -Path $k -Name ProxyOverride -Value $o.proxyOverride } else { Remove-ItemProperty -Path $k -Name ProxyOverride -ErrorAction SilentlyContinue }
        } elseif ((GetV 'ProxyOverride') -eq $oursList) {
          # 旧版备份里根本没存这个字段（这次就是这么被坑的），用户的原值已经找不回来了。
          # 但当前值如果是游隼硬写的那条，说明就是我们覆盖的，至少把自己那条撤掉，
          # 别让它在代理已经关掉之后还继续生效（内网 OA / 银行客户端会莫名连不上）。
          Remove-ItemProperty -Path $k -Name ProxyOverride -ErrorAction SilentlyContinue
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
