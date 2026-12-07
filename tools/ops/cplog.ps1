$R="$env:USERPROFILE\rbx"; $fs=[IO.File]::Open("$R\logs\api.log",'Open','Read',[IO.FileShare]'ReadWrite,Delete'); $o=[IO.File]::Create("$R\apilog.copy"); $fs.CopyTo($o); $o.Close(); $fs.Close()
