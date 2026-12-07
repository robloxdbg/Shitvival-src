Get-CimInstance Win32_Process -Filter "Name='cmd.exe'" | ? { $_.CommandLine -match 'rbx\\logs' } | % { taskkill /T /F /PID $_.ProcessId | Out-Null }
Get-Process RyzonRccService -EA 0 | Stop-Process -Force
