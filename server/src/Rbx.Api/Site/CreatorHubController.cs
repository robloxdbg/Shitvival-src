using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public partial class CreatorHubController(AppDb db, IConfiguration config, CreatorStore store) : ControllerBase
{
    const int MaxExperiences = 50;
    static readonly string[] Visibilities = ["public", "private"];

    string Root => Path.Combine(config["Pages:Root"] ?? Path.Combine(AppContext.BaseDirectory, "pages"), "creator-hub");

    string DomainFor()
    {
        var host = Request.Host.Host;
        var domains = (config["Site:Domains"] ?? config["Site:Domain"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var d in domains)
            if (host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)) return d;
        return config["Site:Domain"] ?? "";
    }

    // Domains with their own create.* host name in DNS. The others serve Creator Hub at /creator-hub.
    internal static bool HasCreateHost(IConfiguration config, string domain) =>
        (config["Site:CreatorDomains"] ?? "ryzon.wtf").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(domain, StringComparer.OrdinalIgnoreCase);

    string StudioUrl()
    {
        var d = DomainFor();
        return HasCreateHost(config, d) ? $"https://create.{d}/" : "/creator-hub";
    }

    string MainUrl()
    {
        var d = DomainFor();
        return string.IsNullOrEmpty(d) ? "/" : $"https://{d}/";
    }

    // The Creator Hub UI is the real create.roblox.com Next.js app (mirrored under pages/create); the APIs behind it are ours.
    const string AssetsHost = "https://assets.create.roblox.com";
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Rewritten = new();

    // A bare host literal ("https://apis.roblox.com") becomes an absolute same-origin URL: the app passes it to new URL(), which rejects relative paths.
    [GeneratedRegex(@"""https://([a-z0-9-]+)\.roblox\.com""")]
    private static partial Regex BareHost();

    // Service hosts the app builds at run time ("https://" + service + ".roblox.com") go through this server's /_h/<service> instead.
    [GeneratedRegex(@"""https://""\.concat\(([\w$]+),""\.""\)\.concat\(""roblox\.com""\)|""https://""\.concat\(([\w$]+),""\.roblox\.com""\)")]
    private static partial Regex RuntimeHost();

    [GeneratedRegex(@"""https://ecsv2\.""\.concat\(([\w$]+)\)")]
    private static partial Regex EventHost();

    static string Localize(string text)
    {
        text = text.Replace(AssetsHost, "/_h/create-assets");
        text = BareHost().Replace(text, "(location.origin+\"/_h/$1\")");
        text = RuntimeHost().Replace(text, m => $"(location.origin+\"/_h/\".concat({(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)}))");
        text = text.Replace("\"https://ecsv2.\".concat(\"roblox.com\")", "(location.origin+\"/_h/ecsv2\")");
        text = EventHost().Replace(text, "(location.origin+\"/_h/ecsv2\"+(0&&$1||\"\"))");
        text = text.Replace("\"https://www.\".concat(\"roblox.com\"", "location.origin.replace(\"//create.\",\"//\").concat(\"\"");
        text = text.Replace("\"/barista-feature-flags/", "\"/_h/apis/barista-feature-flags/");
        return SiteRewrite.Text(text);
    }

    string CreateRoot => Path.Combine(config["Pages:Root"] ?? Path.Combine(AppContext.BaseDirectory, "pages"), "create");

    [HttpGet("/creator-hub")]
    [HttpGet("/creator-hub/{**path}", Order = 1)]
    public IActionResult Legacy(string? path = null)
    {
        if (path is not null && path.StartsWith("api/", StringComparison.OrdinalIgnoreCase)) return NotFound();
        return Redirect(StudioUrl());
    }

    [HttpGet("/_h/create")]
    [HttpGet("/_h/create/{**path}")]
    public IActionResult CreateHost(string? path = null)
    {
        var p = (path ?? "").Trim('/');
        if (p.Contains("..") || Path.HasExtension(p) && !p.EndsWith(".html")) return NotFound();
        if (p.Length == 0) return Redirect("/dashboard/creations");
        // An experience's bare URL opens its overview, as on the original site.
        var bare = Regex.Match(p, @"^dashboard/creations/experiences/(\d+)$");
        if (bare.Success) return Redirect($"/dashboard/creations/experiences/{bare.Groups[1].Value}/overview");
        // Each route has its own static page (its own scripts and __NEXT_DATA__), mirrored under pages/create/routes.
        var (page, query) = MatchRoute("/" + p);
        var html = Rewritten.GetOrAdd("route:" + page, _ =>
        {
            var file = Path.Combine(CreateRoot, "routes", (page.Trim('/').Replace('/', '~') is { Length: > 0 } n ? n : "index") + ".html");
            if (!System.IO.File.Exists(file)) file = Path.Combine(CreateRoot, "shell.html");
            return Localize(System.IO.File.ReadAllText(file)).Replace("</head>", "<style>button[aria-label=\"Search\"],button[aria-label=\"Notifications\"]{display:none!important}</style></head>").Replace("</body>", "<script src=\"/_h/create-brand/create.js?v=1\" defer></script></body>");
        });
        if (query.Count > 0) html = html.Replace("\"query\":{}", $"\"query\":{JsonSerializer.Serialize(query)}");
        Response.Headers.CacheControl = "no-cache";
        return Content(html, "text/html; charset=utf-8");
    }

    static readonly FileExtensionContentTypeProvider Types = new();

    List<string>? _routes;

    (string Page, Dictionary<string, string> Query) MatchRoute(string path)
    {
        _routes ??= Rewritten.GetOrAdd("routes", _ =>
        {
            var dir = Directory.GetDirectories(Path.Combine(CreateRoot, "assets"))[0];
            var manifest = Directory.GetFiles(Path.Combine(dir, "_next", "static"), "_buildManifest.js", SearchOption.AllDirectories).First();
            return string.Join("\n", Regex.Matches(System.IO.File.ReadAllText(manifest), @"^\s\s""(/[^""]*)"":", RegexOptions.Multiline).Select(m => m.Groups[1].Value));
        }).Split('\n').ToList();
        path = path.TrimEnd('/');
        if (path.Length == 0) path = "/";
        foreach (var route in _routes.OrderBy(r => r.Count(c => c == '[')).ThenByDescending(r => r.Length))
        {
            var names = new List<string>();
            var pattern = "^" + Regex.Replace(Regex.Escape(route).Replace("\\[", "["), @"\[(\.\.\.)?([\w-]+)\]", m =>
            {
                names.Add(m.Groups[2].Value);
                return m.Groups[1].Success ? "(.+)" : "([^/]+)";
            }) + "$";
            var match = Regex.Match(path, pattern);
            if (!match.Success) continue;
            var q = new Dictionary<string, string>();
            for (var i = 0; i < names.Count; i++) q[names[i]] = match.Groups[i + 1].Value;
            return (route, q);
        }
        return ("/dashboard/creations", new Dictionary<string, string>());
    }

    [HttpGet("/_h/create-assets/{**path}")]
    public async Task<IActionResult> CreateAssets(string path, [FromServices] IHttpClientFactory http)
    {
        if (path.Contains("..") || !SafePath().IsMatch(path)) return NotFound();
        var file = Path.Combine(CreateRoot, "assets", path);
        if (!System.IO.File.Exists(file))
        {
            try
            {
                var bytes = await http.CreateClient().GetByteArrayAsync($"{AssetsHost}/{path}");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await System.IO.File.WriteAllBytesAsync(file, bytes);
            }
            catch { return NotFound(); }
        }
        if (!Types.TryGetContentType(file, out var type)) type = "application/octet-stream";
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        if (type is "text/javascript" or "application/javascript" or "text/css")
        {
            var text = Rewritten.GetOrAdd(path, _ => Localize(System.IO.File.ReadAllText(file)));
            return Content(text, type + "; charset=utf-8");
        }
        return PhysicalFile(file, type);
    }

    // Our own scripts and images for the hub; the create.* host cannot reach /brand (sub-domain paths are prefixed with /_h/create).
    [HttpGet("/_h/create-brand/{name}")]
    public IActionResult CreateBrand(string name)
    {
        if (name is not ("create.js" or "system-mark-white.png")) return NotFound();
        Response.Headers.CacheControl = "no-store";
        var file = Path.Combine(AppContext.BaseDirectory, "Site", "brand", name);
        return PhysicalFile(file, name.EndsWith(".js") ? "text/javascript; charset=utf-8" : "image/png");
    }

    [HttpGet("/creator-studio")]
    [HttpGet("/creator-studio/{**path}")]
    public IActionResult CreatorStudio() => Redirect(StudioUrl());

    [GeneratedRegex(@"^[\w./~-]+$")]
    private static partial Regex SafePath();

    [HttpGet("/creator-hub/api/session")]
    public object Session()
    {
        var me = HttpContext.CurrentUserOrNull();
        return new { user = me is null ? null : new { id = me.Id, name = me.Username, displayName = me.DisplayName } };
    }

    IQueryable<Experience> Mine(long userId) =>
        db.Experiences.Where(e => e.CreatorType == CreatorType.User && e.CreatorTargetId == userId);

    async Task<object> Project(Experience e) => new
    {
        id = e.Id, placeId = e.RootPlaceId, name = e.Name, description = e.Description,
        visibility = e.IsPublic ? "public" : "private", maxPlayers = e.MaxPlayers, genre = e.Genre, visits = e.Visits,
        likes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == e.Id && v.Up),
        
        playable = store.Read(e.Id).Published > 0,
        createdAt = e.CreatedAt, updatedAt = e.UpdatedAt,
    };

    [HttpGet("/creator-hub/api/projects")]
    public async Task<object> Projects()
    {
        var me = HttpContext.RequireUser();
        var rows = await Mine(me.Id).AsNoTracking().OrderByDescending(e => e.UpdatedAt).ToListAsync();
        var projects = new List<object>();
        foreach (var e in rows) projects.Add(await Project(e));
        return new { projects, genres = Genres.All };
    }

    [HttpGet("/creator-hub/api/projects/{id:long}")]
    public async Task<object> One(long id) => await Project(await Own(id));

    async Task<Experience> Own(long id)
    {
        var me = HttpContext.RequireUser();
        return await Mine(me.Id).FirstOrDefaultAsync(e => e.Id == id) ?? throw ApiException.NotFound("Experience not found.");
    }

    
    static void Apply(Experience e, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        string? Text(string key) => !body.TryGetProperty(key, out var v) ? null
            : v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : throw ApiException.BadRequest(1, $"Invalid {key}.");
        if (Text("name") is { } name)
            e.Name = name.Length is >= 1 and <= 50 ? name : throw ApiException.BadRequest(2, "The name must be 1-50 characters.");
        if (Text("description") is { } description)
            e.Description = description.Length <= 1000 ? description : throw ApiException.BadRequest(3, "The description is limited to 1000 characters.");
        if (Text("visibility") is { } visibility)
            e.IsPublic = Visibilities.Contains(visibility) ? visibility == "public" : throw ApiException.BadRequest(4, "Visibility is public or private.");
        if (body.TryGetProperty("maxPlayers", out var m))
            e.MaxPlayers = m.ValueKind == JsonValueKind.Number && m.TryGetInt32(out var n) && n is >= 1 and <= 700
                ? n : throw ApiException.BadRequest(5, "Max players must be 1-700.");
        if (body.TryGetProperty("genre", out var g))
            e.Genre = g.ValueKind == JsonValueKind.Null || g.ValueKind == JsonValueKind.String && g.GetString() == "" ? null
                : g.ValueKind == JsonValueKind.String && Genres.All.Contains(g.GetString()!) ? g.GetString() : throw ApiException.BadRequest(6, "Unknown genre.");
    }

    [HttpPost("/creator-hub/api/projects")]
    public async Task<object> Create([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        if (await Mine(me.Id).CountAsync() >= MaxExperiences) throw ApiException.Conflict(7, $"You can have at most {MaxExperiences} experiences.");
        var e = new Experience { CreatorType = CreatorType.User, CreatorTargetId = me.Id, IsPublic = false, Source = RowSource.User };
        Apply(e, body);
        if (e.Name.Length == 0) throw ApiException.BadRequest(2, "The name must be 1-50 characters.");
        db.Experiences.Add(e);
        await db.SaveChangesAsync();
        return await Project(e);
    }

    [HttpPatch("/creator-hub/api/projects/{id:long}")]
    public async Task<object> Update(long id, [FromBody] JsonElement body)
    {
        var e = await Own(id);
        Apply(e, body);
        e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return await Project(e);
    }

    [HttpDelete("/creator-hub/api/projects/{id:long}")]
    public async Task<object> Delete(long id)
    {
        var e = await Own(id);
        db.Experiences.Remove(e);
        await db.SaveChangesAsync();
        return new { ok = true };
    }

    
    [HttpGet("/creator-hub/api/assets")]
    public async Task<object> Assets()
    {
        var me = HttpContext.RequireUser();
        var rows = await db.CatalogItems.AsNoTracking()
            .Where(i => i.CreatorType == CreatorType.User && i.CreatorTargetId == me.Id)
            .OrderByDescending(i => i.CreatedAt).Take(200).ToListAsync();
        return new
        {
            assets = rows.Select(i => new
            {
                id = i.Id, name = i.Name, kind = AvatarController.TypeNames.GetValueOrDefault(i.AssetTypeId, i.ItemType.ToString()),
                price = i.IsForSale ? i.PriceRobux : null, forSale = i.IsForSale, createdAt = i.CreatedAt,
            }),
        };
    }

    [HttpGet("/creator-hub/api/transactions")]
    public async Task<object> Transactions()
    {
        var me = HttpContext.RequireUser();
        var rows = await db.Transactions.AsNoTracking().Where(t => t.UserId == me.Id).OrderByDescending(t => t.Id).Take(100).ToListAsync();
        return new
        {
            balance = await db.Users.Where(u => u.Id == me.Id).Select(u => u.Robux).SingleAsync(),
            transactions = rows.Select(t => new { id = t.Id, kind = t.Kind.ToString(), description = t.Description, amount = t.Amount, createdAt = t.CreatedAt }),
        };
    }

    [HttpGet("/creator-hub/api/summary")]
    public async Task<object> Summary()
    {
        var me = HttpContext.RequireUser();
        var mine = Mine(me.Id);
        var ids = mine.Select(e => e.Id);
        var since = DateTime.UtcNow.AddDays(-7);
        return new
        {
            experiences = await mine.CountAsync(),
            visits = await mine.SumAsync(e => (long?)e.Visits) ?? 0,
            likes = await db.ExperienceVotes.CountAsync(v => v.Up && ids.Contains(v.ExperienceId)),
            players7d = await db.ExperiencePlays.Where(p => p.LastPlayedAt >= since && ids.Contains(p.ExperienceId)).Select(p => p.UserId).Distinct().CountAsync(),
            items = await db.CatalogItems.CountAsync(i => i.CreatorType == CreatorType.User && i.CreatorTargetId == me.Id),
        };
    }

    
    [HttpGet("/creator-hub/api/analytics/{id:long}")]
    public async Task<object> Analytics(long id, [FromQuery] int days = 14)
    {
        var e = await Own(id);
        days = Math.Clamp(days, 1, 60);
        var first = DateTime.UtcNow.Date.AddDays(1 - days);
        var plays = await db.ExperiencePlays.AsNoTracking().Where(p => p.ExperienceId == e.Id && p.LastPlayedAt >= first).Select(p => p.LastPlayedAt).ToListAsync();
        var votes = await db.ExperienceVotes.AsNoTracking().Where(v => v.ExperienceId == e.Id && v.Up && v.CreatedAt >= first).Select(v => v.CreatedAt).ToListAsync();
        var dates = Enumerable.Range(0, days).Select(i => first.AddDays(i)).ToList();
        return new
        {
            days,
            labels = dates.Select(d => d.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture)),
            players = dates.Select(d => plays.Count(p => p.Date == d)),
            likes = dates.Select(d => votes.Count(v => v.Date == d)),
        };
    }
}
