$s=Get-Content "$env:USERPROFILE\rbx\start-rbx.ps1" -Raw
$env:PGPASSWORD=[regex]::Match($s,"Password=([^;']+)").Groups[1].Value
& C:\pgsql\bin\psql.exe -h 127.0.0.1 -U postgres -d rbx -f "$env:USERPROFILE\rbx\q.sql" 2>&1
