$places = Get-ChildItem C:\Users\Administrator\ryzon\server\uploads\places -Directory | ForEach-Object {
    $f = Get-ChildItem $_.FullName -File | Where-Object { $_.Extension -in '.rbxl', '.rbxlx' } | Sort-Object LastWriteTime | Select-Object -Last 1
    if ($f) { [pscustomobject]@{ Dir = $_.Name; File = $f.FullName } }
}
$port = 53970
foreach ($pl in $places) {
    $port++
    $si = New-Object Diagnostics.ProcessStartInfo 'C:\rv\rcc-test\RyzonRCCService.exe'
    $si.WorkingDirectory = 'C:\rv\rcc-test'; $si.UseShellExecute = $false; $si.CreateNoWindow = $true
    $si.RedirectStandardOutput = $true; $si.RedirectStandardError = $true
    $si.EnvironmentVariables['DOTNET_ROOT'] = 'C:\dotnet'
    $si.EnvironmentVariables['RYZON_DATASTORE_DIR'] = "C:\rv\ds-scan-$($pl.Dir)"
    $si.Arguments = "-gameport:$port -controlport:$($port + 11500) -placeid:999$($pl.Dir) -place:$($pl.File) -logdir:logs\scan"
    $p = [Diagnostics.Process]::Start($si)
    $o = $p.StandardOutput.ReadToEndAsync(); $e = $p.StandardError.ReadToEndAsync()
    $p.WaitForExit(25000) | Out-Null
    if (-not $p.HasExited) { $p.Kill() }; $p.WaitForExit(5000) | Out-Null
    $lines = ($o.Result + "`n" + $e.Result) -split "`r?`n"
    $hidden = $lines | Select-String 'not sent to clients' | Select-Object -First 1
    "== dir $($pl.Dir) $([IO.Path]::GetFileName($pl.File))"
    if ($hidden) { $hidden.Line.Substring($hidden.Line.IndexOf('(class')) } else { "  (nothing hidden)" }
}
