# Runs the whole Ryzon server on this PC as ryzon.wtf:
#   1. its own PostgreSQL cluster (data\pg, 127.0.0.1:5433; your other PostgreSQL is not touched)
#   2. the website/API (server\src\Rbx.Api) on http://ryzon.wtf (port 80) and http://127.0.0.1:12000
#   3. the avatar render service (render\server.js, 127.0.0.1:5098) when its packages are installed
#   4. game servers: the API starts RyzonRCC (RyzonRCCService.exe, built here) per place on UDP 53640+
# Usage: "Run Ryzon.cmd"  (or run-ryzon.ps1 [-Stop] [-SeedDev] [-NoBuild])
# Run "Set Hosts (admin).cmd" once so ryzon.wtf and its subdomains resolve to this PC.
param([switch]$Stop, [switch]$SeedDev, [switch]$NoBuild, [string]$Domain = 'ryzon.wtf',
    # Roblox's web client gateway for "Play on web" (VerityCC\WebClient); none = no web play
    [string]$WebClient = (Join-Path $env:USERPROFILE 'Documents\VerityCC\newrepo'), [int]$WebPort = 8080)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$logs = Join-Path $root 'logs'; New-Item -ItemType Directory -Force $logs | Out-Null
$secrets = Join-Path $root '.secrets'; New-Item -ItemType Directory -Force $secrets | Out-Null
$pgData = Join-Path $root 'data\pg'
$pgPort = 5433
$pids = Join-Path $logs 'pids.txt'

function Get-Secret([string]$name) {
    $file = Join-Path $secrets $name
    if (-not (Test-Path $file)) {
        $bytes = New-Object byte[] 18; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
        [IO.File]::WriteAllText($file, ([Convert]::ToBase64String($bytes) -replace '[+/=]', 'x'))
    }
    (Get-Content $file -Raw).Trim()
}
function Find-PgBin {
    $bin = Get-ChildItem 'C:\Program Files\PostgreSQL\*\bin\pg_ctl.exe' -ErrorAction SilentlyContinue |
        Sort-Object { [int]($_.Directory.Parent.Name -replace '\D', '') } -Descending | Select-Object -First 1
    if (-not $bin) { throw 'PostgreSQL is not installed (C:\Program Files\PostgreSQL\<version>\bin).' }
    $bin.DirectoryName
}
function Test-Port([int]$port) {
    $c = New-Object Net.Sockets.TcpClient
    try { $c.ConnectAsync('127.0.0.1', $port).Wait(500) -and $c.Connected } catch { $false } finally { $c.Close() }
}

$pgBin = Find-PgBin
if ($Stop) {
    if (Test-Path $pids) {
        foreach ($id in Get-Content $pids) { try { Stop-Process -Id ([int]$id) -Force -ErrorAction Stop; "stopped $id" } catch {} }
        Remove-Item $pids
    }
    Get-Process RyzonRCCService -ErrorAction SilentlyContinue | Stop-Process -Force
    if (Test-Path "$pgData\postmaster.pid") { Start-Process "$pgBin\pg_ctl.exe" -ArgumentList @('-D', "`"$pgData`"", 'stop', '-m', 'fast') -WindowStyle Hidden -Wait; 'database stopped' }
    return
}

# ---- 1. database ----------------------------------------------------------------------------------------
$pgPassword = Get-Secret 'pg.password'
$env:PGPASSWORD = $pgPassword
if (-not (Test-Path "$pgData\PG_VERSION")) {
    Write-Host "creating the database cluster in $pgData"
    New-Item -ItemType Directory -Force $pgData | Out-Null
    $pw = Join-Path $secrets 'pg.pwfile'; [IO.File]::WriteAllText($pw, $pgPassword)
    & "$pgBin\initdb.exe" -D $pgData -U postgres --pwfile=$pw -E UTF8 --locale=C --auth=scram-sha-256 | Out-Null
    Remove-Item $pw
    if ($LASTEXITCODE) { throw 'initdb failed' }
}
if (-not (Test-Port $pgPort)) {
    Write-Host "starting PostgreSQL on 127.0.0.1:$pgPort"
    # not piped: postgres.exe inherits pg_ctl's handles, and a pipe would never close
    $pg = Start-Process "$pgBin\pg_ctl.exe" -ArgumentList @('-D', "`"$pgData`"", '-l', "`"$(Join-Path $logs 'postgres.log')`"",
        '-o', "`"-p $pgPort -c listen_addresses=127.0.0.1`"", 'start') -WindowStyle Hidden -PassThru
    for ($i = 0; $i -lt 30 -and -not (Test-Port $pgPort); $i++) { Start-Sleep 1 }
    if (-not (Test-Port $pgPort)) { throw "PostgreSQL did not start; see $logs\postgres.log" }
}
$exists = & "$pgBin\psql.exe" -h 127.0.0.1 -p $pgPort -U postgres -tAc "select 1 from pg_database where datname='rbx'"
if ("$exists".Trim() -ne '1') { & "$pgBin\createdb.exe" -h 127.0.0.1 -p $pgPort -U postgres rbx; Write-Host 'created database rbx' }

# ---- 2. website / API -------------------------------------------------------------------------------------
$api = Join-Path $root 'server\src\Rbx.Api'
# the game server: always RyzonRCC from this repo, built on each start unless -NoBuild
$rccProject = Join-Path $root 'RyzonRCC'
$rcc = Join-Path $rccProject 'bin\Release\net8.0\RyzonRCCService.exe'
if ((Test-Path $rccProject) -and (-not $NoBuild -or -not (Test-Path $rcc))) {
    dotnet build $rccProject -c Release -nologo -v q | Select-Object -Last 2
    if ($LASTEXITCODE) { throw 'RyzonRCC build failed' }
}
# its X25519 key pair (keys\ is not in git): made on first run
if ((Test-Path $rcc) -and -not (Test-Path (Join-Path $rccProject 'keys\server.pub'))) { & $rcc --genkeys | Out-Host }
if (-not (Test-Path $rcc)) { Write-Warning "no game server at $rcc; joins will be refused" }
# the API starts only this RyzonRCC build and gives joining clients its keys\server.pub (ClientPublicKeyData)
$env:Rcc__Root = $rccProject
$env:ConnectionStrings__Default = "Host=127.0.0.1;Port=$pgPort;Database=rbx;Username=postgres;Password=$pgPassword;Maximum Pool Size=30"
$env:Database__MigrateOnStartup = 'true'
$env:Pages__Root = Join-Path $root 'pages'
$env:Uploads__Dir = Join-Path $root 'server\uploads'
$env:Site__Domain = $Domain
$env:Site__Aliases = 'pekora.lat,rbolock.tk'   # Ryzon's other domains (patched host names: pekora.lat for older launchers, rbolock.tk for the 2026E Studio build)
$env:Site__Domains = "$Domain,pekora.lat,rbolock.tk"
$env:Cookies__Secure = 'false'
# Asset delivery for assets Roblox will not hand out anonymously: an alt account's session, when one is present (the
# website and the render service both use it). Without it both fall back to Roblox's public paths.
$altCookie = Join-Path $root 'render\.secrets\alt.cookie'
if (Test-Path $altCookie) { $env:Assets__CookieFile = $altCookie; $env:RBX_COOKIE_FILE = $altCookie }
# second account: tried when the first is rate limited or refused
$altCookie2 = Join-Path $root 'render\.secrets\alt2.cookie'
if (Test-Path $altCookie2) { $env:Assets__CookieFile2 = $altCookie2; $env:RBX_COOKIE_FILE_2 = $altCookie2 }
$env:Rcc__Address = '127.0.0.1'
$env:Rcc__Port = '53640'
$env:Rcc__FirstJobPort = '53640'
$env:Render__Url = 'http://127.0.0.1:5098'
$env:WebPlay__Url = "http://localhost:$WebPort"   # the web client needs HTTPS or localhost
$env:ASPNETCORE_URLS = 'http://0.0.0.0:80;http://127.0.0.1:12000'
# HTTPS on 443 for the game client, which only talks HTTPS (certificate: tools\make-local-tls.ps1, made once)
$tlsScript = Join-Path $root 'tools\make-local-tls.ps1'
if (Test-Path $tlsScript) { & $tlsScript -Domains (@($Domain) + ($env:Site__Aliases -split ',' | ForEach-Object Trim)) } else { Write-Host 'HTTPS skipped: tools\make-local-tls.ps1 is missing' }
$pfx = Join-Path $secrets 'tls\site.pfx'
if (Test-Path $pfx) {
    $env:ASPNETCORE_URLS += ';https://0.0.0.0:443'
    $env:Kestrel__Certificates__Default__Path = $pfx
    $env:Kestrel__Certificates__Default__Password = (Get-Content "$pfx.password" -Raw).Trim()
}
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DEV_SEED_PASSWORD = Get-Secret 'dev-seed.password'
$dll = Join-Path $api 'bin\Release\net8.0\Rbx.Api.dll'
if (-not $NoBuild -or -not (Test-Path $dll)) {
    Write-Host 'building the website (dotnet build)...'
    dotnet build $api -c Release -nologo -v q | Select-Object -Last 3
    if ($LASTEXITCODE) { throw 'dotnet build failed' }
}
if ($SeedDev) { Push-Location (Split-Path $dll); dotnet $dll --seed-dev; Pop-Location }

$started = @()
if (Test-Port 12000) { Write-Host 'the website is already running' }
else {
    $p = Start-Process dotnet -ArgumentList "`"$dll`"" -WorkingDirectory (Split-Path $dll) -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $logs 'api.log') -RedirectStandardError (Join-Path $logs 'api.err.log')
    $started += $p.Id
    Write-Host -NoNewline 'starting the website'
    for ($i = 0; $i -lt 90 -and -not (Test-Port 12000); $i++) { Start-Sleep 1; Write-Host -NoNewline '.'; if ($p.HasExited) { break } }
    Write-Host ''
    if (-not (Test-Port 12000)) { throw "the website did not start; see $logs\api.log and api.err.log" }
}

# the games in places-default\ (once each; the website has migrated the database by now)
& (Join-Path $root 'tools\add-default-places.ps1') -Root $root -PgBin $pgBin -PgPort $pgPort -PgPassword $pgPassword

# ---- 3. render service --------------------------------------------------------------------------------------
$render = Join-Path $root 'render'
# the 0.712 player next to this folder (..\Client) has the shaders and sky the native renderer reads
$clientDir = Join-Path (Split-Path $root) 'Client'
if (-not $env:RBX_CLIENT_DIR -and (Test-Path (Join-Path $clientDir 'shaders\shaders_glsl3.pack'))) { $env:RBX_CLIENT_DIR = $clientDir }
if (Test-Port 5098) { }
elseif (Test-Path (Join-Path $render 'node_modules')) {
    $p = Start-Process node -ArgumentList 'server.js' -WorkingDirectory $render -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $logs 'render.log') -RedirectStandardError (Join-Path $logs 'render.err.log')
    $started += $p.Id
} else { Write-Host 'render service skipped (run "npm install" in render\ to enable avatar thumbnails)' }

# ---- 4. web client gateway ("Play on web") ------------------------------------------------------------------
if (Test-Port $WebPort) { }
elseif (Test-Path (Join-Path $WebClient 'tools\server.js')) {
    $env:PORT = "$WebPort"; $env:RYZON_API = 'http://127.0.0.1:12000'; $env:STUDIO_PLACE_ID = '0'
    $p = Start-Process node -ArgumentList 'tools\server.js' -WorkingDirectory $WebClient -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $logs 'webclient.log') -RedirectStandardError (Join-Path $logs 'webclient.err.log')
    $started += $p.Id
} else { Write-Host "web play skipped: no web client gateway at $WebClient" }

if ($started) { Add-Content $pids $started }
Write-Host ''
Write-Host "Ryzon is up:  http(s)://$Domain/  and  http(s)://pekora.lat/   (admin: http://admin.$Domain/)"
Write-Host "  API on http://127.0.0.1:12000, database 127.0.0.1:$pgPort, game servers on UDP 53640+"
Write-Host "  Play on web: http://localhost:$WebPort (game pages link there)"
Write-Host "  logs: $logs     stop: run-ryzon.ps1 -Stop"
$hostsHit = Select-String -Path "$env:SystemRoot\System32\drivers\etc\hosts" -Pattern "\s$([regex]::Escape($Domain))\s*$" -Quiet
if (-not $hostsHit) { Write-Warning "$Domain is not in the hosts file yet: run 'Set Hosts (admin).cmd'." }
