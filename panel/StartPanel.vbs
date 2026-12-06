Dim sh, fso, base, root, node, srv, rc, backoff, t0, dur
Set sh = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
base = fso.GetParentFolderName(WScript.ScriptFullName)
root = fso.GetParentFolderName(base)
node = root & "\node.exe"
If Not fso.FileExists(node) Then node = "node.exe"
srv = base & "\server.js"
backoff = 3
Do
  t0 = Now
  rc = sh.Run("""" & node & """ """ & srv & """", 0, True)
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
