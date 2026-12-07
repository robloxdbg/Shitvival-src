using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.ResponseCompression;
using System.IO.Compression;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Notifications;
using Rbx.Api.Premium;

var builder = WebApplication.CreateBuilder(args);

var cs = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings__Default is not set (see .env.example).");
builder.Services.AddDbContext<AppDb>(o => o.UseNpgsql(cs));
builder.Services.AddScoped<SessionService>();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<LoginLimiter>();
builder.Services.AddSingleton<CreatorStore>();
builder.Services.AddSingleton<GameJobs>();
builder.Services.AddHostedService(s => s.GetRequiredService<GameJobs>());
builder.Services.AddSingleton<Rbx.Api.Site.GroupImageStore>();
builder.Services.AddSingleton<Rbx.Api.Site.GameMediaStore>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<GroupOptions>(builder.Configuration.GetSection("Groups"));
builder.Services.Configure<EconomyOptions>(builder.Configuration.GetSection("Economy"));
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<PremiumService>();
if (builder.Configuration.GetValue("Premium:RenewalWorkerEnabled", true)) builder.Services.AddHostedService<PremiumRenewalWorker>();
builder.Services.AddHttpClient("cdn");
builder.Services.AddHttpClient("render");
builder.Services.AddHttpClient("assetdelivery").ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = false,
    UseCookies = false,
    AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate,
});
builder.Services.AddHttpClient("assetdelivery-fallback").ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = false,
    UseCookies = false,
    AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate,
});
builder.Services.AddSingleton<Rbx.Api.Site.RobloxAssetFetch>();
builder.Services.AddSingleton<Rbx.Api.Site.DiscordDm>();
builder.Services.AddHttpClient<Turnstile>();
builder.Services.AddSingleton<Rbx.Api.Site.AvatarRender>();
builder.Services.AddSingleton<Rbx.Api.Site.PlatformConfig>();
builder.Services.AddSingleton<Rbx.Api.Site.SiteShell>();
builder.Services.AddSignalR();
builder.Services.AddSingleton<Rbx.Api.Realtime.RealtimePublisher>();
builder.Services.AddSingleton<Rbx.Api.Infrastructure.PresenceService>();
builder.Services.AddHostedService<Rbx.Api.Realtime.PresenceBroadcaster>();
builder.Services.AddControllers(o => o.Filters.Add<ApiExceptionFilter>())
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = ValidationResponse.Factory);

builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<BrotliCompressionProvider>();
    o.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
builder.Services.AddRequestDecompression(); 

var app = builder.Build();
// Strip trailing DNS-root dot (e.g. "ryzon.wtf." from patched 0.712 clients) before host routing/cookies.
app.Use((ctx, next) =>
{
    var host = ctx.Request.Host;
    if (host.Host.EndsWith('.'))
        ctx.Request.Host = host.Port is int port ? new HostString(host.Host.TrimEnd('.'), port) : new HostString(host.Host.TrimEnd('.'));
    return next();
});
app.UseRequestDecompression();
app.UseResponseCompression();

var assets = app.Services.GetRequiredService<Rbx.Api.Site.RobloxAssetFetch>();
var sessions = assets.Cookies();
app.Logger.LogInformation("asset delivery: {Count} alt-account cookie(s) {Files}", sessions.Count,
    sessions.Count == 0 ? "(none: set Assets:CookieFile or RBX_COOKIE_FILE)" : string.Join(", ", sessions.Select(s => Path.GetFileName(s.File))));

if (app.Configuration.GetValue("Database:MigrateOnStartup", false))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDb>().Database.Migrate();
}




var adminAnyHost = app.Configuration.GetValue("Admin:AllowAnyHost", false);
app.Use((ctx, next) =>
{
    var adminHost = ctx.Request.Host.Host.StartsWith("admin.", StringComparison.OrdinalIgnoreCase);
    var path = ctx.Request.Path;
    if (path.StartsWithSegments("/__admin"))
    {
        if (!adminHost && !adminAnyHost) { ctx.Response.StatusCode = 404; return Task.CompletedTask; }
        
        if (path == "/__admin") { ctx.Response.Redirect("/__admin/" + ctx.Request.QueryString); return Task.CompletedTask; }
    }
    else if (adminHost) ctx.Request.Path = "/__admin" + (path == "/" ? "" : path.Value);
    return next();
});



app.Use((ctx, next) =>
{
    var host = ctx.Request.Host.Host;
    // Only redirect browser HTML navigations off www.* so Roblox Client/Studio API & auth calls to www.<domain> are never 302'd.
    if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
        && (HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method))
        && ctx.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)
        && !ctx.Request.Path.StartsWithSegments("/Login", StringComparison.OrdinalIgnoreCase)
        && !ctx.Request.Path.StartsWithSegments("/Game", StringComparison.OrdinalIgnoreCase)
        && !ctx.Request.Path.StartsWithSegments("/asset", StringComparison.OrdinalIgnoreCase)
        && !ctx.Request.Path.StartsWithSegments("/oauth", StringComparison.OrdinalIgnoreCase))
    {
        var apex = host[4..];
        ctx.Response.Redirect($"https://{apex}{ctx.Request.Path}{ctx.Request.QueryString}", permanent: false);
        return Task.CompletedTask;
    }
    return next();
});

var siteDomains = new[] { app.Configuration["Site:Domains"], app.Configuration["Site:Domain"], app.Configuration["Site:Aliases"] }
    .SelectMany(s => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();
// Links to the Creator Hub are rewritten to /_h/create/...; on the main site send them to the create.<domain> subdomain instead.
if (siteDomains.Length > 0)
    app.Use((ctx, next) =>
    {
        var host = ctx.Request.Host.Host;
        if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path.StartsWithSegments("/_h/create", out var rest))
        {
            var main = siteDomains.FirstOrDefault(d => host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.Equals("www." + d, StringComparison.OrdinalIgnoreCase));
            if (main is not null)
            {
                ctx.Response.Redirect($"https://create.{main}{(rest.HasValue ? rest.Value : "/")}{ctx.Request.QueryString}");
                return Task.CompletedTask;
            }
        }
        return next();
    });
if (siteDomains.Length > 0)
    app.Use((ctx, next) =>
    {
        var host = ctx.Request.Host.Host;
        var matched = siteDomains.FirstOrDefault(d => host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
        if (matched is not null)
        {
            var service = host[..^(matched.Length + 1)].ToLowerInvariant();
            // setup1.<domain> is the 16-character alias the patched bootstrapper uses in place of setup.rbxcdn.com.
            if (service == "setup1") service = "setup";
            // The Creator Hub shares the site's image and asset paths (thumbnails come back as /thumbs/...), so those stay unprefixed.
            var sharedPath = service == "create" && new[] { "/thumbs", "/group-images", "/game-media", "/uploaded-assets", "/landing-assets", "/cdn", "/images", "/fonts", "/asset", "/asset-cache", "/asset-content", "/brand", "/js", "/css" }
                .Any(prefix => ctx.Request.Path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));
            if (service is not ("www" or "admin") && !sharedPath && !ctx.Request.Path.StartsWithSegments("/_h") && !ctx.Request.Path.StartsWithSegments("/__admin") && !ctx.Request.Path.StartsWithSegments("/creator-hub"))
                ctx.Request.Path = $"/_h/{service}" + ctx.Request.Path.Value;
        }
        return next();
    });


app.Use((ctx, next) =>
{
    var p = ctx.Request.Path.Value;
    if (p is not null && p.StartsWith("/_h/", StringComparison.Ordinal))
        while (p.Contains("//")) ctx.Request.Path = p = p.Replace("//", "/");
    return next();
});


Rbx.Api.Site.WebClientProxy.Use(app);
app.Use((ctx, next) => { if (ctx.Request.Path.StartsWithSegments("/_h/www", out var rest)) ctx.Request.Path = rest.HasValue ? rest : "/"; return next(); });
// Always-on, token-free trace of the calls that start, end or hand over a session, so a client "logged me out" report can be traced:
// method, path (no query string), status, whether the request carried a session cookie, and the caller's user agent.
app.Use(async (ctx, next) =>
{
    await next();
    var p = ctx.Request.Path.Value ?? "";
    if (p.Contains("/login", StringComparison.OrdinalIgnoreCase) || p.Contains("/logout", StringComparison.OrdinalIgnoreCase) || p.Contains("authentication-ticket", StringComparison.OrdinalIgnoreCase)
        || p.Contains("Negotiate", StringComparison.OrdinalIgnoreCase) || p.Contains("PlaceLauncher", StringComparison.OrdinalIgnoreCase) || p.Contains("join-game", StringComparison.OrdinalIgnoreCase)
        || p.Contains("Join.ashx", StringComparison.OrdinalIgnoreCase) || p.Contains("verify-ticket", StringComparison.OrdinalIgnoreCase))
    {
        var ua = ctx.Request.Headers.UserAgent.ToString();
        Console.WriteLine($"AUTHTRACE {DateTime.UtcNow:O} {ctx.Request.Method} {p} -> {ctx.Response.StatusCode} cookie={(ctx.Request.Cookies.Count > 0 ? "yes" : "no")} ua={(ua.Length > 70 ? ua[..70] : ua)}");
    }
});
if (Environment.GetEnvironmentVariable("Api__LogRequests") == "1")
    app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Method == "POST" && new[] { "thumbnails", "get-profiles", "widgets/hydrate", "assets/batch" }.Any(s => ctx.Request.Path.Value?.Contains(s) == true))
        {
            ctx.Request.EnableBuffering();
            using var r = new StreamReader(ctx.Request.Body, leaveOpen: true);
            Console.WriteLine($"REQ {ctx.Request.Method} {ctx.Request.Path}{ctx.Request.QueryString} BODY {await r.ReadToEndAsync()}");
            ctx.Request.Body.Position = 0;
        }
        else Console.WriteLine($"REQ {ctx.Request.Method} {ctx.Request.Path}{(ctx.Request.Path.StartsWithSegments("/auth/discord") ? "" : ctx.Request.QueryString.ToString())}");
        await next();
    });
app.UseWebSockets();

app.UseStatusCodePagesWithReExecute("/_404", "?path={0}");
app.UseMiddleware<LocaleHtmlMiddleware>();
app.UseRouting(); 
app.UseMiddleware<SessionMiddleware>();

// Pages are only viewable to signed-in users. Anonymous visitors get the sign-in
// page (or the main domain's sign-in page when they land on create.*).
app.Use(async (ctx, next) =>
{
    if (ctx.CurrentUserOrNull() is not null || !(HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method)))
    {
        await next();
        return;
    }

    var path = ctx.Request.Path;
    var value = path.Value ?? "/";
    var publicPath = value is "/" or "/login" or "/newlogin" or "/signup" or "/CreateAccount"
            or "/account/signupredir" or "/download/client" or "/health" or "/favicon.ico" or "/robots.txt"
        || path.StartsWithSegments("/auth/discord")
        || path.Equals(new PathString("/v1/discord/bot/accounts"))
        || path.StartsWithSegments("/__admin")
        || path.StartsWithSegments("/cdn") || path.StartsWithSegments("/js") || path.StartsWithSegments("/css")
        || path.StartsWithSegments("/fonts") || path.StartsWithSegments("/images") || path.StartsWithSegments("/pages")
        || path.StartsWithSegments("/brand") || path.StartsWithSegments("/thumbs")
        || path.StartsWithSegments("/uploaded-assets") || path.StartsWithSegments("/landing-assets")
        || path.StartsWithSegments("/group-images") || path.StartsWithSegments("/game-media")
        || path.StartsWithSegments("/Login", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/Game", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/asset", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/asset-cache", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/asset-content", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/marketplace", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/oauth", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/v1", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/v2", StringComparison.OrdinalIgnoreCase)
        || (path.StartsWithSegments("/_h") && !path.StartsWithSegments("/_h/create"));

    if (publicPath)
    {
        await next();
        return;
    }

    var host = ctx.Request.Host.Host;
    ctx.Response.Redirect(host.StartsWith("create.", StringComparison.OrdinalIgnoreCase)
        ? $"https://{host[7..]}/"
        : "/?returnUrl=" + Uri.EscapeDataString(ctx.Request.Path + ctx.Request.QueryString));
});

app.MapControllers();

app.MapHub<Rbx.Api.Realtime.UserHub>("/_h/realtime", o => o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets);
app.MapHub<Rbx.Api.Realtime.UserHub>("/_h/realtime-signalr/userhub", o => o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets);
app.MapGet("/health", () => Results.Ok(new { ok = true }));

if (await OperatorCommands.TryRunAsync(app.Services, args)) return;

app.Run();

public partial class Program;
