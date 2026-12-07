# Publishes ryzon-setup.exe as the client installer on this host (run on the VPS, from the repo root):
#   powershell -File tools\launcher\installer\publish.ps1 [-Exe tools\launcher\installer\ryzon-setup.exe] [-Root C:\ryzon-local\deploy]
# It copies the exe into the current deploy folder under both names the setup service serves (RobloxPlayerInstaller.exe, which
# https://setup1.ryzon.wtf/ answers, and RyzonPlayerInstaller.exe, which /download/client redirects to) and updates the md5/size
# lines of the two manifests. The packages themselves are not touched. No API restart is needed: the setup service reads the files per request.
param([string]$Exe = (Join-Path $PSScriptRoot 'ryzon-setup.exe'), [string]$Root = 'C:\ryzon-local\deploy')
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Exe)) { throw "Missing $Exe" }
$current = Get-Content (Join-Path $Root 'current.json') -Raw | ConvertFrom-Json
$hash = ([string]$current.clientVersionUpload).Substring(8)
$dir = Join-Path $Root $hash
$ver = "version-$hash"
if (-not (Test-Path $dir)) { throw "No deploy folder $dir" }
$md5 = (Get-FileHash -Algorithm MD5 $Exe).Hash.ToLower()
$size = (Get-Item $Exe).Length
foreach ($name in 'RobloxPlayerInstaller.exe', 'RyzonPlayerInstaller.exe') {
    $target = Join-Path $dir "$ver-$name"
    if (Test-Path $target) { Copy-Item $target "$target.prev" -Force }
    Copy-Item $Exe $target -Force
}
[IO.File]::WriteAllText((Join-Path $dir "$ver-rbxInstallerPkgManifest.txt"), "v0`r`nRobloxPlayerInstaller.exe`r`n$md5`r`n$size`r`n$size`r`n")
$pkg = Join-Path $dir "$ver-rbxPkgManifest.txt"
$lines = [IO.File]::ReadAllText($pkg) -split "`r?`n" | Where-Object { $_ -ne '' }
for ($i = 1; $i + 3 -lt $lines.Count; $i += 4) {
    if ($lines[$i] -eq 'RobloxPlayerInstaller.exe') { $lines[$i + 1] = $md5; $lines[$i + 2] = "$size"; $lines[$i + 3] = "$size" }
}
[IO.File]::WriteAllText($pkg, (($lines -join "`r`n") + "`r`n"))
Write-Host "published $ver installer: md5=$md5 size=$size"
Write-Host "check: (Invoke-WebRequest https://setup1.ryzon.wtf/RobloxPlayerInstaller.exe -UseBasicParsing).Content.Length  should be $size"
