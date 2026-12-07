param([string]$filter)
$ErrorActionPreference='Stop'; $r='C:\Users\Vancy\rbx'; $t="$r\test-copy"

New-Item -ItemType Directory -Force "$t\server" | Out-Null
foreach($d in 'src','tests'){ robocopy "$r\roblox-source\server\$d" "$t\server\$d" /MIR /XD bin obj uploads cache /NFL /NDL /NJH /NJS /NP | Out-Null }
if(Test-Path "$r\test-copy.tar"){ tar -xf "$r\test-copy.tar" -C $t; Remove-Item "$r\test-copy.tar" }
if(-not(Test-Path "$t\pages")){ cmd /c mklink /J "$t\pages" "$r\roblox-source\pages" | Out-Null }
if(-not(Test-Path "$t\reference")){ cmd /c mklink /J "$t\reference" "$r\roblox-source\reference" | Out-Null }

$pw=[regex]::Match((Get-Content "$r\start-rbx.ps1" -Raw),"Password=([^;']+)").Groups[1].Value
if(-not $pw){ "no database password found"; exit 1 }
$env:PGPASSWORD=$pw
$test="Host=127.0.0.1;Database=rbx_test;Username=postgres;Password=$pw"
$exists = & C:\pgsql\bin\psql.exe -h 127.0.0.1 -U postgres -d postgres -tAc "select 1 from pg_database where datname='rbx_test'"
if($exists -ne '1'){ & C:\pgsql\bin\psql.exe -h 127.0.0.1 -U postgres -d postgres -c "create database rbx_test" }
$env:ConnectionStrings__Test=$test
Set-Location "$t\server"
$ErrorActionPreference='Continue'
$a=@('test','tests\Rbx.Api.Tests','--nologo','--logger','console;verbosity=normal'); if($filter){ $a+=@('--filter',$filter) }
& 'C:\Program Files\dotnet\dotnet.exe' @a 2>&1 | ForEach-Object { "$_".Replace($pw,'***') } | Set-Content "$t\last.log"
Select-String -Path "$t\last.log" -Pattern '^\s+Failed |Passed!|Failed!|Total tests|^\s+Passed: |^\s+Failed: | error CS' | % { $_.Line }
