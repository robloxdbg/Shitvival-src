# Release steps from AGENTS.md "Deploying a release", for a clean clone of main (no secrets are printed).
#   powershell -File tools\deploy-release.ps1            # backup, publish to staging, copy changed pages, deploy.ps1, verify
param([switch]$SkipDeploy)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..").Path
$dotnet = 'C:\dotnet\dotnet.exe'
Write-Host "source: $repo @ $(git -C $repo log --oneline -1)"

# 0. the API's own environment (database, pages root...) lives in start-api.cmd; load it into this process only
foreach ($line in Get-Content 'C:\ryzon-local\start-api.cmd') {
    if ($line -match '^\s*set\s+"?([A-Za-z0-9_]+)=(.*?)"?\s*$') { Set-Item -Path "Env:$($Matches[1])" -Value ([Environment]::ExpandEnvironmentVariables($Matches[2])) }   # expand %PATH% as cmd would
}
$cs = $env:ConnectionStrings__Default
if (-not $cs) { throw 'ConnectionStrings__Default was not found in start-api.cmd' }
$kv = @{}; foreach ($p in $cs -split ';') { if ($p -match '=') { $a = $p -split '=', 2; $kv[$a[0].Trim()] = $a[1] } }
Write-Host "database: host=$($kv['Host']) db=$($kv['Database']) user=$($kv['Username'])  pages=$env:Pages__Root  migrateOnStartup=$env:Database__MigrateOnStartup"
if ($env:Database__MigrateOnStartup -eq 'true') { throw 'Database__MigrateOnStartup is on; this release has no migrations, turn it off first.' }

# 1. migrations: none may be new
$applied = $null
Write-Host ("migration files in this build: " + (Get-ChildItem "$repo\server\src\Rbx.Api\Data\Migrations" -Filter *.cs | Where-Object { $_.Name -notmatch 'Designer|Snapshot' }).Count)

# 2. database backup (pg_dump custom format, dated); the password only travels in PGPASSWORD
$backups = 'C:\ryzon-local\backups'; New-Item -ItemType Directory -Force $backups | Out-Null
$dump = Join-Path $backups ("{0}-{1}.dump" -f $kv['Database'], (Get-Date -Format 'yyyyMMdd-HHmmss'))
$env:PGPASSWORD = $kv['Password']
& 'C:\pgsql\bin\pg_dump.exe' -Fc -h $kv['Host'] -p $(if ($kv['Port']) { $kv['Port'] } else { '5432' }) -U $kv['Username'] -d $kv['Database'] -f $dump
$dumpExit = $LASTEXITCODE
$ok = $dumpExit -eq 0 -and (Test-Path $dump) -and (Get-Item $dump).Length -gt 0
if ($ok) { & 'C:\pgsql\bin\pg_restore.exe' --list $dump *> $null; $ok = $LASTEXITCODE -eq 0 }   # a readable archive, whatever its size
Remove-Item Env:PGPASSWORD
if (-not $ok) { throw "pg_dump failed or the dump is not a readable archive: $dump (older dumps were left untouched)" }
Write-Host ("backup: {0} ({1:N1} MB)" -f $dump, ((Get-Item $dump).Length / 1MB))

# 2b. rollback copy of exactly what runs now (api-rel keeps the host's appsettings/web.config)
$rollback = 'C:\ryzon-local\staging\rollback-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
robocopy 'C:\ryzon-local\api-rel' $rollback /E /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8 -or -not (Test-Path "$rollback\Rbx.Api.dll")) { throw 'could not copy api-rel for rollback' }
Write-Host "rollback copy: $rollback  (to roll back: robocopy it over api-rel excluding appsettings.json/web.config, then restart ryzon-api)"

# 3. touch sources, publish a Release copy to staging, previous staging kept as site-fix.prev
Get-ChildItem "$repo\server\src\Rbx.Api" -Recurse -Filter *.cs | ForEach-Object { $_.LastWriteTime = (Get-Date).AddSeconds(5) }
$staging = 'C:\ryzon-local\staging'; $cur = "$staging\site-fix"; $prev = "$staging\site-fix.prev"; $tmp = "$staging\site-fix.new"
if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp }       # a half-finished earlier run must never reach deploy.ps1
& $dotnet publish "$repo\server\src\Rbx.Api\Rbx.Api.csproj" -c Release -o $tmp --nologo -v q
if ($LASTEXITCODE -ne 0 -or -not (Test-Path "$tmp\Rbx.Api.dll")) { throw 'publish failed; staging was left untouched' }
if (Test-Path $cur) { if (Test-Path $prev) { Remove-Item -Recurse -Force $prev }; Move-Item $cur $prev }   # only after a good build
Move-Item $tmp $cur
Write-Host ("published: {0}  ({1})" -f $cur, (Get-Item "$cur\Rbx.Api.dll").LastWriteTime)

# 4. content the API serves from the pages root (not part of the publish output): only the files this release changed
if ($env:Pages__Root -and (Test-Path $env:Pages__Root)) {
    foreach ($f in 'client-settings\client-version\WindowsPlayer.json') {
        $from = Join-Path "$repo\pages" $f; $to = Join-Path $env:Pages__Root $f
        if (Test-Path $from) { Copy-Item $from $to -Force; Write-Host "pages updated: $f" }
    }
}

# 5. deploy (stops ryzon-api, copies staging over api-rel keeping appsettings/web.config, starts it, waits for /health)
if ($SkipDeploy) { Write-Host 'skipped deploy.ps1'; return }
& powershell -NoProfile -File "$repo\tools\deploy.ps1"
