#!/bin/bash

set -e
S=$(dirname "$0"); B=/Users/maidar/PROJECTS/ecs/roblox-source; TAG=$1; shift
cd "$S"; COPYFILE_DISABLE=1 tar --no-xattrs -cf d.tar -C $B "$@"
: > expect.txt
for f in "$@"; do o="$S/orig3/${f#server/src/Rbx.Api/}"; [ -f "$o" ] && echo "$(md5 -q "$o") $f" >> expect.txt; done
cat > d.ps1 <<'P'
param($tag)
$R="$env:USERPROFILE\rbx"; $src="$R\roblox-source"; $d='C:\Program Files\dotnet\dotnet.exe'
foreach($l in Get-Content "$R\expect.txt"){ $h,$f=$l -split ' ',2; if((Get-FileHash "$src\$f" -Algorithm MD5).Hash -ne $h){ "ABORT: server copy of $f differs"; exit 1 } }
$files=tar -tf "$R\d.tar" | ?{ $_ -notmatch '/$' }
$bak="$R\bak-$tag"; New-Item -ItemType Directory -Force $bak | Out-Null
$new=@(); foreach($f in $files){ if(Test-Path "$src\$f"){ New-Item -ItemType Directory -Force (Split-Path "$bak\$f") | Out-Null; Copy-Item "$src\$f" "$bak\$f" } else { $new+=$f } }
powershell -File "$R\stop-rbx.ps1"; Start-Sleep 3
tar -xf "$R\d.tar" -C $src; foreach($f in $files){ (Get-Item "$src\$f").LastWriteTime=Get-Date }
Set-Location "$src\server"
& $d build src\Rbx.Api -c Debug 2>&1 | Select-String ' error |Build succeeded|rror\(s\)' | Select-Object -Last 5
if($LASTEXITCODE -ne 0){ "BUILD FAILED, rolling back"; foreach($f in $files){ if(Test-Path "$bak\$f"){ Copy-Item "$bak\$f" "$src\$f" -Force; (Get-Item "$src\$f").LastWriteTime=Get-Date } }; foreach($f in $new){ Remove-Item "$src\$f" }; & $d build src\Rbx.Api -c Debug 2>&1 | Select-Object -Last 3 }
Start-ScheduledTask Rbx
for($i=0;$i -lt 120;$i++){ if((curl.exe -s -m 2 http://localhost:12000/health) -match "ok"){break}; Start-Sleep 1 }
"health " + (curl.exe -s -m 5 http://localhost:12000/health)
Remove-Item "$R\d.tar","$R\expect.txt",$MyInvocation.MyCommand.Path
P
scp -q -o BatchMode=yes d.tar expect.txt d.ps1 xbox3@192.168.1.25:'C:/Users/Vancy/rbx/'
ssh -o BatchMode=yes xbox3@192.168.1.25 "powershell -NoProfile -ExecutionPolicy Bypass -File C:\\Users\\Vancy\\rbx\\d.ps1 $TAG"
