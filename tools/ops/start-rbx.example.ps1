
$R="C:\Users\Vancy\rbx\roblox-source"; $L="C:\Users\Vancy\rbx\logs"; New-Item -ItemType Directory -Force $L | Out-Null
function Run($name,$dir,$exe,$argv,$envs) {
  $cmd = ($envs.GetEnumerator() | % { "set `"$($_.Key)=$($_.Value)`"&&" }) -join ''
  Start-Process cmd.exe -ArgumentList "/s /c `"$cmd `"$exe`" $argv > `"$L\$name.log`" 2>&1`"" -WorkingDirectory $dir -WindowStyle Hidden
}
Start-Service postgresql-16 -ErrorAction SilentlyContinue
Run 'render' "$R\render" 'C:\node22\node.exe' 'server.js' @{PLAYWRIGHT_BROWSERS_PATH='C:\ms-playwright'}
Run 'api' "$R\server" 'C:\Program Files\dotnet\dotnet.exe' 'run --project src\Rbx.Api --no-launch-profile --no-build' @{
  'ConnectionStrings__Default'='Host=localhost;Port=5432;Database=rbx;Username=postgres;Password=<database password>;Maximum Pool Size=30'
  'Database__MigrateOnStartup'='true'; 'Pages__Root'="$R\pages"; 'Uploads__Dir'="$R\server\uploads"
  'ASPNETCORE_URLS'='http://0.0.0.0:12000'; 'Rcc__Root'="$R\RyzonRCC"; 'Admin__AllowAnyHost'='false'; 'Api__LogRequests'='1' }
