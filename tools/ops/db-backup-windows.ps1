$r='C:\Users\Vancy\rbx'
$env:PGPASSWORD=[regex]::Match((Get-Content "$r\start-rbx.ps1" -Raw),"Password=([^;']+)").Groups[1].Value
New-Item -ItemType Directory -Force "$r\db-backups" | Out-Null
$o="$r\db-backups\rbx-$(Get-Date -f yyyyMMdd-HHmmss).dump"
& C:\pgsql\bin\pg_dump.exe -h 127.0.0.1 -U postgres -Fc -f $o rbx; "exit $LASTEXITCODE"; (Get-Item $o).Length
