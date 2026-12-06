' 游隼 Falcon 绿色版 - 一键停止
' 关闭托盘、面板、内核，并还原系统代理设置。不删任何文件。
Option Explicit
Dim sh, fso, dir, setproxy, o, c, me
Set sh = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
setproxy = fso.BuildPath(dir, "set_proxy.ps1")
me = WScript.ScriptFullName

' 先还原系统代理，避免停掉内核后断网
If fso.FileExists(setproxy) Then
  On Error Resume Next
  sh.Run "powershell.exe -NoProfile -ExecutionPolicy Bypass -File """ & setproxy & """ -On 0", 0, True
  On Error Goto 0
End If

' 精确终止本目录的进程（跳过自己这个 wscript.exe，否则脚本会中途死掉）
On Error Resume Next
Set o = GetObject("winmgmts:\\.\root\cimv2")
For Each c In o.ExecQuery("SELECT * FROM Win32_Process")
  If InStr(1, c.CommandLine, dir, vbTextCompare) > 0 Then
    If c.Name = "node.exe" Or c.Name = "Falcon.exe" Or c.Name = "wscript.exe" Or c.Name = "mihomo-windows-amd64.exe" Then
      If InStr(1, c.CommandLine, me, vbTextCompare) = 0 Then c.Terminate()
    End If
  End If
Next
On Error Goto 0
MsgBox "已停止游隼 Falcon，系统代理已还原。", 64, "游隼 Falcon"
