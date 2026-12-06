Dim sh, fso, rc, rcTest, exe, dir, cfg, logf, t0, dur, backoff, sz
Set sh  = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
exe = "D:\Tools\mihomo\mihomo-windows-amd64.exe"
dir = "D:\Tools\mihomo"
cfg = dir & "\config.yaml"
logf = dir & "\logs\daemon.log"
If Not fso.FileExists(exe) Then WScript.Quit 1
If Not fso.FolderExists(dir & "\logs") Then fso.CreateFolder(dir & "\logs")
backoff = 3
Do
  On Error Resume Next
  If fso.FileExists(dir & "\logs\mihomo.log") Then
    sz = fso.GetFile(dir & "\logs\mihomo.log").Size
    If sz > 20971520 Then
      If fso.FileExists(dir & "\logs\mihomo.log.1") Then fso.DeleteFile dir & "\logs\mihomo.log.1", True
      fso.MoveFile dir & "\logs\mihomo.log", dir & "\logs\mihomo.log.1"
    End If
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
      backoff = backoff * 2
      If backoff > 60 Then backoff = 60
    Else
      backoff = 3
    End If
    WScript.Sleep backoff * 1000
  End If
  On Error Goto 0
Loop

Sub Log(msg)
  Dim f
  On Error Resume Next
  Set f = fso.OpenTextFile(logf, 8, True)
  f.WriteLine Now & " " & msg
  f.Close
  On Error Goto 0
End Sub