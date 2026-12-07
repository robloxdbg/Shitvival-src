# Development loop: rebuild RyzonRCC, stop any running job, join a place with the real client, then show the
# client's network log lines and the server's log. Usage: tools\try-join.ps1 [-PlaceId 1000001] [-Seconds 30]
param([long]$PlaceId = 1000001, [int]$Seconds = 30, [string]$ClientPattern = 'Network|RakNet|Raknet|Crypto|Connect|Disconnect|kick|Kick|Error')
$ErrorActionPreference = 'Stop'
$rcc = Split-Path $PSScriptRoot
$client = Join-Path (Split-Path $rcc) 'Client'
Get-Process RobloxPlayerBeta, launcherthingyrelease, RyzonRCCService -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
dotnet build $rcc -c Release -nologo -v q | Select-Object -Last 2
if ($LASTEXITCODE) { throw 'build failed' }
$t0 = Get-Date
Start-Process (Join-Path $client 'launcherthingyrelease.exe') -ArgumentList "ryzonx-player:1+launchmode:play+placeId%3D$PlaceId" -WorkingDirectory $client -WindowStyle Minimized | Out-Null
Start-Sleep $Seconds
$log = Get-ChildItem "$env:LOCALAPPDATA\Roblox\logs\*.log" | Where-Object LastWriteTime -gt $t0 | Sort-Object LastWriteTime -Descending | Select-Object -First 1
Write-Host '===== client ====='
if ($log) { Get-Content $log.FullName | Select-String $ClientPattern | Select-Object -Last 40 | ForEach-Object { $_.Line.Substring(0, [Math]::Min(260, $_.Line.Length)) } }
Write-Host '===== server ====='
$job = Get-ChildItem (Join-Path $rcc "bin\Release\net8.0\logs\jobs\$PlaceId") -Filter *.log -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($job) { Get-Content $job.FullName -Tail 60 }
Get-Process RobloxPlayerBeta -ErrorAction SilentlyContinue | Stop-Process -Force
