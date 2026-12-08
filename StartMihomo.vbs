Dim sh, fso, rc, rcTest, exe, dir, cfg, logf, t0, dur, backoff, sz, failFast
Set sh  = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
dir = fso.GetParentFolderName(WScript.ScriptFullName)
exe = dir & "\mihomo-windows-amd64.exe"
cfg = dir & "\config.yaml"
logf = dir & "\logs\daemon.log"
If Not fso.FileExists(exe) Then WScript.Quit 1
If Not fso.FolderExists(dir & "\logs") Then fso.CreateFolder(dir & "\logs")
backoff = 3
failFast = 0
' 10820 已经在监听说明已经有内核在跑（另一个守护实例或用户手动启动的），
' 这时再起一个只会抢端口失败，于是每个守护都无限重启内核。直接退出，让在跑的那个负责。
If PortBusy() Then
  Log "port 10820 already listening, this watchdog exits"
  WScript.Quit 0
End If
Do
  On Error Resume Next
  If fso.FileExists(dir & "\logs\mihomo.log") Then
    sz = fso.GetFile(dir & "\logs\mihomo.log").Size
    If sz > 20971520 Then
      If fso.FileExists(dir & "\logs\mihomo.log.1") Then fso.DeleteFile dir & "\logs\mihomo.log.1", True
      fso.MoveFile dir & "\logs\mihomo.log", dir & "\logs\mihomo.log.1"
    End If
  End If
  If PortBusy() Then
    Log "port 10820 taken by another core, watchdog exits"
    WScript.Quit 0
  End If
  rcTest = sh.Run("""" & exe & """ -t -d """ & dir & """ -f """ & cfg & """", 0, True)
  If rcTest <> 0 Then
    Log "config test failed rc=" & rcTest & ", retry in 60s"
    WScript.Sleep 60000
  Else
    Log "starting mihomo"
    t0 = Now
    rc = sh.Run("""" & exe & """ -d """ & dir & """ -f """ & cfg & """", 0, True)
    dur = DateDiff("s", t0, Now)
    Log "mihomo exited rc=" & rc & " after " & dur & "s"
    If dur < 10 Then
      failFast = failFast + 1
      If failFast >= 3 Then
        Log "core keeps dying, watchdog exits (another core probably owns the port)"
        WScript.Quit 0
      End If
      backoff = backoff * 2
      If backoff > 60 Then backoff = 60
    Else
      failFast = 0
      backoff = 3
    End If
    WScript.Sleep backoff * 1000
  End If
  On Error Goto 0
Loop

Function PortBusy()
  Dim e, out, lines, i, ln
  PortBusy = False
  On Error Resume Next
  Set e = sh.Exec("cmd /c netstat -ano -p tcp")
  out = e.StdOut.ReadAll
  ' 只看 LISTENING：TIME_WAIT 里也会出现 ":10820 "，那是断开的旧连接，不代表端口被占
  If Len(out) > 0 Then
    lines = Split(out, vbCrLf)
    For i = 0 To UBound(lines)
      ln = lines(i)
      If InStr(ln, ":10820 ") > 0 And InStr(UCase(ln), "LISTENING") > 0 Then PortBusy = True
    Next
  End If
  On Error Goto 0
End Function

Sub Log(msg)
  Dim f
  On Error Resume Next
  Set f = fso.OpenTextFile(logf, 8, True)
  f.WriteLine Now & " " & msg
  f.Close
  On Error Goto 0
End Sub