Dim sh, rc, backoff, t0, dur
Set sh = CreateObject("WScript.Shell")
backoff = 3
Do
  t0 = Now
  rc = sh.Run("""node.exe"" ""D:\Tools\mihomo\panel\server.js""", 0, True)
  If rc = 2 Then Exit Do
  If rc = 3 Then WScript.Sleep 30000
  dur = DateDiff("s", t0, Now)
  If dur < 10 Then
    backoff = backoff * 2
    If backoff > 60 Then backoff = 60
  Else
    backoff = 3
  End If
  WScript.Sleep backoff * 1000
Loop
