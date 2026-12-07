# Reference only: runs the 2026E Studio build as a game server (Roblox's own server code) so its traffic can be recorded
# through RyzonRCC's relay mode. RyzonRCC itself never runs Studio. Usage: tools\studio-server.ps1 [-Port 53700] [-Place file]
param([int]$Port = 53700, [long]$PlaceId = 1000001, [long]$UniverseId = 4,
    [string]$Place = (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'Ryzon Site and Webserver\server\uploads\places\4\v1.rbxlx'),
    [int]$WaitSeconds = 90, [switch]$LocalFile)
$studio = Join-Path (Split-Path (Split-Path $PSScriptRoot)) '2026EStudio'
Get-Process RobloxStudioBeta -ErrorAction SilentlyContinue | Stop-Process -Force
# Studio's -localPlaceFile cannot take a path with spaces: use a copy under %TEMP%
$copyDir = Join-Path $env:TEMP 'RyzonStudioServer'; New-Item -ItemType Directory -Force $copyDir | Out-Null
$copy = Join-Path $copyDir ("place" + [IO.Path]::GetExtension($Place)); Copy-Item $Place $copy -Force
if ($copy -match ' ') { throw "TEMP path has spaces: $copy" }
$Place = $copy
$t0 = Get-Date
# without -LocalFile Studio downloads the place by -placeId from the site's asset service, as the reference does
$fileArgs = if ($LocalFile) { @('-localPlaceFile', $Place) } else { @() }
$p = Start-Process (Join-Path $studio 'RobloxStudioBeta.exe') -WorkingDirectory $studio -PassThru -ArgumentList (@(
    '-task', 'StartServer') + $fileArgs + @('-port', $Port, '-placeId', $PlaceId, '-universeId', $UniverseId,
    '-creatorId', '1', '-creatorType', '0', '-placeVersion', '1', '-numTestServerPlayersUponStartup', '0',
    '-instanceId', 'StudioServer', '-gameId', 'Test', '-Console'))
for ($i = 0; $i -lt $WaitSeconds; $i += 3) {
    Start-Sleep 3
    if ($p.HasExited) { Write-Host 'studio exited'; break }
    if ([Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveUdpListeners() | Where-Object Port -eq $Port) { Write-Host "studio server listening on UDP $Port after ${i}s"; break }
}
$log = Get-ChildItem "$env:LOCALAPPDATA\Roblox\logs\*Studio*.log" | Where-Object LastWriteTime -gt $t0 | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($log) { Write-Host "log: $($log.FullName)"; Get-Content $log.FullName | Select-String 'Login|oauth|Fatal|Started server|listen|Error' | Where-Object { $_.Line -notmatch 'ComponentManager|IXP' } | Select-Object -Last 14 | ForEach-Object { $_.Line.Substring(0, [Math]::Min(230, $_.Line.Length)) } }
