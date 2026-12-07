using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

/// <summary>
/// The browser client: Roblox's own play page and WebAssembly engine, fetched once by tools/fetch-webclient.sh into
/// WebClient:Root (default pages/webclient) and served from here, with every roblox.com / rbxcdn.com call answered by this API
/// through /proxy/&lt;url&gt; (see <see cref="WebClientProxy"/>). Nothing is fetched from Roblox at runtime.
/// </summary>
[ApiController]
public class WebClientController(IConfiguration cfg) : ControllerBase
{
    string Root => cfg["WebClient:Root"] ?? Path.Combine(cfg["Pages:Root"] ?? AppContext.BaseDirectory, "webclient");
    static readonly string ShimPath = Path.Combine(AppContext.BaseDirectory, "Site", "webclient", "shim.js");

    void Isolate()
    {
        // SharedArrayBuffer (the engine's threads) needs cross-origin isolation.
        Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
        Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
        Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
    }

    string? Current()
    {
        var f = Path.Combine(Root, "current");
        return System.IO.File.Exists(f) ? System.IO.File.ReadAllText(f).Trim() : null;
    }

    [HttpGet("/webclient/shim.js")]
    public IActionResult Shim() { Isolate(); Response.Headers.CacheControl = "no-cache"; return PhysicalFile(ShimPath, "text/javascript"); }

    [HttpGet("/games/start")]
    public IActionResult Start()
    {
        Isolate();
        var page = Path.Combine(Root, "site", "start.html");
        if (!System.IO.File.Exists(page)) return StatusCode(503, "The web client files are not installed (tools/fetch-webclient.sh).");
        if (HttpContext.CurrentUserOrNull() is null) return Redirect("/login?returnUrl=" + Uri.EscapeDataString(Request.Path + Request.QueryString));
        var html = System.IO.File.ReadAllText(page).Replace("<head>", "<head><script src=\"/webclient/shim.js\"></script>", StringComparison.Ordinal);
        Response.Headers.CacheControl = "no-store";
        return Content(html, "text/html");
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> Patched = new();
    static readonly System.Text.RegularExpressions.Regex Leave = new(
        @"(?:window\.)?location\.(?:replace|assign)\(\s*""https://www\.""\.concat\(\w+\)\.concat\((?<path>[^()]+)\)\s*\)", System.Text.RegularExpressions.RegexOptions.Compiled);
    static readonly System.Text.RegularExpressions.Regex Params = new(@"function\s+\w*\s*\(\s*(\w+)\s*,", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The play page's own build assets, at /&lt;40 hex&gt;/...</summary>
    [HttpGet("/{build:regex(^[[0-9a-f]]{{40}}$)}/{**rest}")]
    public IActionResult Site(string build, string rest)
    {
        var path = Path.Combine(Root, "site", build, rest);
        if (!rest.EndsWith(".js", StringComparison.Ordinal) || !System.IO.File.Exists(path)) return Serve(path);
        // Roblox's own play-page code sends the visitor to https://www.roblox.com/games/start?...&wasmRedirect=1 whenever a check fails (signed out,
        // no join id, no playtest grant) and keeps every fetch on roblox.com. The same code runs here; only that redirect is replaced by the shim's
        // handler, which stays on this site and names the reason. Matched by shape, not by variable names, so a newer Roblox build still patches.
        var patched = Patched.GetOrAdd(path + "|" + System.IO.File.GetLastWriteTimeUtc(path).Ticks, _ =>
        {
            var js = System.IO.File.ReadAllText(path);
            var hit = Leave.Match(js);
            if (!hit.Success) return null;
            return Leave.Replace(js, m =>
            {
                var head = js.LastIndexOf("function ", m.Index, StringComparison.Ordinal);
                var reason = head >= 0 && Params.Match(js, head) is { Success: true, Index: var at } pm && at == head ? pm.Groups[1].Value : "undefined";
                return "window.__ryzonRedirect(String(" + reason + ")," + m.Groups["path"].Value + ")";
            });
        });
        if (patched is null) return Serve(path);
        Isolate();
        Response.Headers.CacheControl = "no-cache";
        return Content(patched, "text/javascript", Encoding.UTF8);
    }

    /// <summary>The engine, as the loader asks for it: setup.rbxcdn.com/webclient/&lt;upload&gt;-RobloxWebClient/&lt;file&gt; (through /proxy/).</summary>
    [HttpGet("/_h/setup/webclient/{dir}/{**file}", Order = -100)]
    public IActionResult Engine(string dir, string file)
    {
        var upload = dir.EndsWith("-RobloxWebClient", StringComparison.Ordinal) ? dir[..^"-RobloxWebClient".Length] : "";
        var cur = Current();
        if (upload.Length == 0 || cur is null || upload != cur && !System.IO.Directory.Exists(Path.Combine(Root, "engine", upload))) upload = cur ?? "";
        var path = Path.Combine(Root, "engine", upload, file);
        if (file == "WebClient.js" && System.IO.File.Exists(path))
        {
            Isolate();
            var shim = System.IO.File.ReadAllText(ShimPath);
            return Content(shim + "\n" + System.IO.File.ReadAllText(path), "text/javascript", Encoding.UTF8);
        }
        return Serve(path);
    }

    [HttpGet("/_h/clientsettings/v2/client-version/WebClientApp")]
    [HttpGet("/_h/clientsettingscdn/v2/client-version/WebClientApp")]
    public IActionResult ClientVersion()
    {
        var cur = Current();
        var f = cur is null ? null : Path.Combine(Root, "engine", cur, "client-version.json");
        return f is not null && System.IO.File.Exists(f) ? PhysicalFile(f, "application/json") : NotFound();
    }

    /// <summary>The play page lets an account in only through its rollout or a playtest grant; every Ryzon account has the grant.</summary>
    [HttpGet("/_h/apis/guac-v2/v1/playtest-access/{placeId}", Order = -100)]
    public object PlaytestAccess(string placeId) => new { hasAccess = true };

    /// <summary>Engine flag overrides (FFlags) for the web client; empty means the build's own defaults.</summary>
    [HttpGet("/_h/clientsettings/v2/settings/application/WebClientApp", Order = -100)]
    [HttpGet("/_h/clientsettingscdn/v2/settings/application/WebClientApp", Order = -100)]
    [HttpGet("/_h/clientsettingscdn/v2/settings/application/WebClientApp/bucket/{bucket}", Order = -100)]
    public IActionResult WebFlags()
    {
        var f = Path.Combine(Root, "flags.json");
        return System.IO.File.Exists(f) ? PhysicalFile(f, "application/json") : Content("{\"applicationSettings\":{}}", "application/json");
    }

    IActionResult Serve(string path)
    {
        Isolate();
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(Path.GetFullPath(Root) + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !System.IO.File.Exists(full)) return NotFound();
        new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider { Mappings = { [".wasm"] = "application/wasm", [".webm"] = "video/webm", [".woff2"] = "font/woff2" } }
            .TryGetContentType(full, out var ct);
        Response.Headers.CacheControl = "public, max-age=3600";
        return PhysicalFile(full, ct ?? "application/octet-stream", enableRangeProcessing: true);
    }

    /// <summary>
    /// WebSocket to UDP relay for the engine's local-relay transport: the client sends "hello from browser", then "forward host:port",
    /// gets "forwarding", and from then on every binary message is one datagram. Only the game servers' ports on this machine are allowed.
    /// </summary>
    [HttpGet("/local-relay")]
    public async Task Relay()
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest) { Response.StatusCode = 400; return; }
        if (HttpContext.CurrentUserOrNull() is null) { Response.StatusCode = 401; return; }
        var first = cfg.GetValue("Rcc:FirstJobPort", 53640);
        using var ws = await HttpContext.WebSockets.AcceptWebSocketAsync();
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        var ct = HttpContext.RequestAborted;
        IPEndPoint? dest = null;
        Task? pump = null;
        var buf = new byte[65536];
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult r;
                do { r = await ws.ReceiveAsync(buf, ct); ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
                if (r.MessageType == WebSocketMessageType.Close) break;
                if (r.MessageType == WebSocketMessageType.Text)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(Encoding.UTF8.GetString(ms.ToArray()), @"^forward (.+):(\d+)$");
                    if (!m.Success) continue;
                    var port = int.Parse(m.Groups[2].Value);
                    if (port < first || port > first + 200) break;
                    dest = new IPEndPoint(IPAddress.Loopback, port);
                    pump ??= Task.Run(async () =>
                    {
                        while (!ct.IsCancellationRequested)
                        {
                            var res = await udp.ReceiveAsync(ct);
                            await ws.SendAsync(res.Buffer, WebSocketMessageType.Binary, true, ct);
                        }
                    }, ct);
                    await ws.SendAsync(Encoding.UTF8.GetBytes("forwarding"), WebSocketMessageType.Text, true, ct);
                }
                else if (dest is not null) await udp.SendAsync(ms.ToArray(), dest, ct);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException or ObjectDisposedException or SocketException) { }
    }
}

/// <summary>
/// /proxy/https://&lt;host&gt;/&lt;path&gt; (what the engine's apiProxy/cdnProxy produce) is rewritten to this site's own route for that service:
/// api.roblox.com -> /_h/api, setup.rbxcdn.com -> /_h/setup, www.roblox.com -> /, other *.rbxcdn.com -> /cdn/&lt;host&gt;.
/// </summary>
public static class WebClientProxy
{
    public static void Use(WebApplication app) => app.Use((ctx, next) =>
    {
        var p = ctx.Request.Path.Value;
        if (p is not null && p.StartsWith("/proxy/", StringComparison.Ordinal))
        {
            var rest = p["/proxy/".Length..];
            var m = System.Text.RegularExpressions.Regex.Match(rest, @"^https?:/+(?<h>[^/]+)(?<p>/.*)?$");
            if (m.Success)
            {
                var host = m.Groups["h"].Value.ToLowerInvariant();
                var path = m.Groups["p"].Success ? m.Groups["p"].Value : "/";
                var mm = System.Text.RegularExpressions.Regex.Match(host, @"^(?<sub>[a-z0-9-]+(?:\.[a-z0-9-]+)*?)\.(?<dom>roblox\.com|robloxlabs\.com|rbxinfra\.com|rbxcdn\.com)$");
                if (mm.Success)
                {
                    var sub = mm.Groups["sub"].Value;
                    if (mm.Groups["dom"].Value == "rbxcdn.com" && sub is not "setup" and not "apis") ctx.Request.Path = "/cdn/" + sub + path;
                    else if (sub is "www") ctx.Request.Path = path;
                    else ctx.Request.Path = "/_h/" + sub.Split('.')[0] + path;
                }
                else if (host is "roblox.com") ctx.Request.Path = path;
            }
        }
        return next();
    });
}
