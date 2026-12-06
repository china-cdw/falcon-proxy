' 游隼 Falcon 绿色版 - 一键启动
' 解压到任意目录，双击本文件即可。不需要安装、不需要管理员权限。
Option Explicit
Dim sh, fso, dir, panel, srv, core, exe, cfg, rc, busy
Set sh = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
panel = fso.BuildPath(dir, "panel")
srv = fso.BuildPath(panel, "server.js")
core = fso.BuildPath(dir, "mihomo-windows-amd64.exe")
cfg = fso.BuildPath(dir, "config.yaml")

If Not fso.FileExists(srv) Then
  MsgBox "找不到 panel\server.js，请确认压缩包已完整解压。", 16, "游隼 Falcon"
  WScript.Quit 1
End If

' 端口冲突检查：绿色版与已安装版都用 10820/10830，同时跑会互相抢
busy = PortBusy(10830)
If busy And Not PanelIsOurs() Then
  MsgBox "端口 10830 已被另一个程序占用（多半是已安装版游隼，或其它代理软件）。" & vbCrLf & vbCrLf & _
    "两个游隼不能同时运行，否则会互相抢占导致无网络。" & vbCrLf & _
    "请先退出已安装版（或其它代理软件）再启动本程序。", 48 + 1, "游隼 Falcon - 端口被占用"
  WScript.Quit 1
End If

' 内核缺失时给出明确指引
If Not fso.FileExists(core) Then
  Dim ans
  ans = MsgBox("没有找到代理内核 mihomo-windows-amd64.exe。" & vbCrLf & _
    "面板仍可打开，但代理无法使用。" & vbCrLf & vbCrLf & _
    "点击「是」打开官方下载地址（下载后把 exe 放到本目录，再双击本文件）。", _
    48 + 1, "游隼 Falcon - 缺少内核")
  If ans = 1 Then
    On Error Resume Next
    sh.Run "https://github.com/MetaCubeX/mihomo/releases/latest"
    On Error Goto 0
  End If
End If

' 面板：没在监听 10830 就拉起（StartPanel.vbs 自带守护与退避）
If Not PanelIsOurs() Then
  sh.Run """" & fso.BuildPath(panel, "StartPanel.vbs") & """", 0, False
  WScript.Sleep 2500
End If

' 内核：有 exe 且没在跑就拉起（StartMihomo.vbs 自带守护与退避）
If fso.FileExists(core) Then
  If Not ProcRunning("mihomo-windows-amd64.exe") Then
    sh.Run """" & fso.BuildPath(dir, "StartMihomo.vbs") & """", 0, False
    WScript.Sleep 2000
  End If
End If

' 托盘客户端
If Not ProcRunning("Falcon.exe") Then
  rc = sh.Run("""" & fso.BuildPath(dir, "Falcon.exe") & """", 1, False)
End If

' 端口 10830 是否被占用
Function PortBusy(p)
  Dim o, c
  PortBusy = False
  On Error Resume Next
  Set o = GetObject("winmgmts:\\.\root\cimv2")
  For Each c In o.ExecQuery("SELECT * FROM Win32_Process WHERE Name='node.exe'")
    If InStr(1, c.CommandLine, "server.js", vbTextCompare) > 0 Then PortBusy = True
  Next
  On Error Goto 0
End Function

' 占用者是否是本目录下的面板
Function PanelIsOurs()
  Dim o, c
  PanelIsOurs = False
  On Error Resume Next
  Set o = GetObject("winmgmts:\\.\root\cimv2")
  For Each c In o.ExecQuery("SELECT * FROM Win32_Process WHERE Name='node.exe'")
    If InStr(1, c.CommandLine, "server.js", vbTextCompare) > 0 And InStr(1, c.CommandLine, dir, vbTextCompare) > 0 Then PanelIsOurs = True
  Next
  On Error Goto 0
End Function

Function ProcRunning(nm)
  Dim o, c
  ProcRunning = False
  On Error Resume Next
  Set o = GetObject("winmgmts:\\.\root\cimv2")
  For Each c In o.ExecQuery("SELECT * FROM Win32_Process WHERE Name='" & nm & "'")
    If InStr(1, c.CommandLine, dir, vbTextCompare) > 0 Then ProcRunning = True
  Next
  On Error Goto 0
End Function
