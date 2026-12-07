Get-Date -f HH:mm:ss
# running RyzonRCC game servers: place id and the last line of that job's newest log
$jobs = Join-Path $PSScriptRoot '..\..\RyzonRCC\bin\Release\net8.0\logs\jobs'
Get-CimInstance Win32_Process -Filter "Name='RyzonRCCService.exe'" | % { if($_.CommandLine -match '-placeid:(\d+)'){ $m=$matches[1]; $f=Get-ChildItem (Join-Path $jobs $m) -Filter *.log -ea 0 | Sort-Object LastWriteTime | Select-Object -Last 1; $l=if($f){ [string](Get-Content $f.FullName -Tail 1) } else { '' }; "$m : $($l.Substring(0,[Math]::Min(90,$l.Length)))" } }
