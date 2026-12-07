# Builds the Ryzon launcher from Roblox's real 712 bootstrapper + our runtime patcher.
#   powershell -File tools\launcher\build-launcher.ps1 [-Domain pekora.lat] [-Out C:\ryzon-local\launcher-out]
# Output: <Out>\RyzonPlayerInstaller.exe (patched bootstrapper), <Out>\RyzonxPlayerBeta.exe (runtime patcher, goes next to RobloxPlayerBeta.exe),
#         <Out>\RyzonDomain.txt. Roblox's binary is downloaded from its CDN every time and is never committed.
param([string]$Domain = 'pekora.lat', [string]$SetupHost = '', [string]$Out = 'C:\ryzon-local\launcher-out', [string]$Python = 'python')
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($Domain.Length -ne 10) { throw "Domain must be exactly 10 characters (the length of roblox.com), got '$Domain'." }
New-Item -ItemType Directory -Force -Path "$Out\orig" | Out-Null

$version = 'version-b130242ed064436f'   # WindowsPlayer 0.712.0.7120919 (DeployHistory.txt)
$orig = "$Out\orig\$version-RobloxPlayerInstaller.exe"
if (-not (Test-Path $orig)) {
    Write-Host "downloading $version-RobloxPlayerInstaller.exe from setup.rbxcdn.com"
    Invoke-WebRequest -UseBasicParsing "https://setup.rbxcdn.com/$version-RobloxPlayerInstaller.exe" -OutFile $orig
}

Write-Host "patching bootstrapper for $Domain"
if (-not $SetupHost) { $SetupHost = "setup.$Domain" }
if ($SetupHost.Length -ne 16) { throw "SetupHost must be exactly 16 characters (the length of setup.rbxcdn.com), got '$SetupHost'." }
& $Python "$here\patch_bootstrapper.py" $orig "$Out\RyzonPlayerInstaller.exe" --domain $Domain --setup-host $SetupHost
if ($LASTEXITCODE -ne 0) { throw 'bootstrapper patch failed' }

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
Write-Host 'compiling the runtime patcher'
& $csc /nologo /optimize+ /platform:x64 /target:winexe "/out:$Out\RyzonxPlayerBeta.exe" "$here\RyzonxPlayerBeta.cs"
if ($LASTEXITCODE -ne 0) { throw 'csc failed' }
Set-Content -NoNewline -Encoding ASCII "$Out\RyzonDomain.txt" $Domain
Get-ChildItem $Out -File | ForEach-Object { '{0,10}  {1}' -f $_.Length, $_.Name }
