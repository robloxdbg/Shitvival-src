using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

/// <summary>
/// The desktop app's Accessory Adjustment and Edit Profile Picture screens, rebuilt for the web from the client's own
/// assets (Site/avatar-studio: the AvatarSceneNew stage baked by render/tools/bake-avatar-scene.js, Builder Sans, BuilderIcons).
/// </summary>
[ApiController]
public class AvatarStudioController(AppDb db, AvatarRender render) : ControllerBase
{
    static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["studio.js"] = "text/javascript; charset=utf-8", ["studio.css"] = "text/css; charset=utf-8",
        ["three.module.min.js"] = "text/javascript; charset=utf-8", ["OBJLoader.js"] = "text/javascript; charset=utf-8", ["MTLLoader.js"] = "text/javascript; charset=utf-8",
        ["avatar-scene.json"] = "application/json", ["avatar-scene.bin"] = "application/octet-stream", ["avatar-shadow.png"] = "image/png", ["classic-scene.json"] = "application/json", ["classic-scene.bin"] = "application/octet-stream",
        ["scene-dark.png"] = "image/png", ["scene-light.png"] = "image/png",
        ["BuilderSans-Regular.woff2"] = "font/woff2", ["BuilderSans-Medium.woff2"] = "font/woff2", ["BuilderSans-Bold.woff2"] = "font/woff2",
        ["BuilderIcons-Regular.woff2"] = "font/woff2", ["BuilderIcons-Filled.woff2"] = "font/woff2",
    };

    static string Dir => Path.Combine(AppContext.BaseDirectory, "Site", "avatar-studio");

    [HttpGet("/avatar-studio/{name}")]
    public IActionResult Asset(string name)
    {
        if (!Files.TryGetValue(name, out var type)) return NotFound();
        Response.Headers.CacheControl = name is "studio.js" or "studio.css" ? "no-cache" : "public, max-age=86400";
        return PhysicalFile(Path.Combine(Dir, name), type);
    }

    /// <summary>The captured pages (gift cards, download) ask for Builder Sans at /pages/assets/; SemiBold is served as Medium.</summary>
    [HttpGet("/pages/assets/{name}")]
    public IActionResult PageFont(string name)
    {
        if (name == "BuilderSans-SemiBold.woff2") name = "BuilderSans-Medium.woff2";
        if (!name.StartsWith("Builder", StringComparison.Ordinal) || !Files.TryGetValue(name, out var type)) return NotFound();
        Response.Headers.CacheControl = "public, max-age=86400";
        return PhysicalFile(Path.Combine(Dir, name), type);
    }

    // the classic room's baked textures (render/tools/bake-classic-scene.js)
    [HttpGet("/avatar-studio/classic-tex/{name}")]
    public IActionResult ClassicTexture(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(name, @"^\d+\.(png|jpg|webp)$");
        if (!m.Success) return NotFound();
        Response.Headers.CacheControl = "public, max-age=86400";
        return PhysicalFile(Path.Combine(Dir, "classic-tex", name), m.Groups[1].Value == "jpg" ? "image/jpeg" : "image/" + m.Groups[1].Value);
    }

    [HttpGet("/my/avatar/adjust")]
    public Task<IActionResult> Adjust() => Page("adjust");

    [HttpGet("/my/avatar/profile-picture")]
    public Task<IActionResult> ProfilePicture() => Page("profile-picture");

    static (DateTime Stamp, string Id) buildId;
    static string Build()
    {
        var js = Path.Combine(Dir, "studio.js"); var css = Path.Combine(Dir, "studio.css");
        var stamp = new[] { System.IO.File.GetLastWriteTimeUtc(js), System.IO.File.GetLastWriteTimeUtc(css) }.Max();
        if (buildId.Id is null || buildId.Stamp != stamp)
        {
            using var md5 = System.Security.Cryptography.MD5.Create();
            var bytes = System.IO.File.ReadAllBytes(js).Concat(System.IO.File.ReadAllBytes(css)).ToArray();
            buildId = (stamp, Convert.ToHexString(md5.ComputeHash(bytes))[..10].ToLowerInvariant());
        }
        return buildId.Id;
    }

    async Task<IActionResult> Page(string mode)
    {
        if (HttpContext.CurrentUserOrNull() is not { } me) return Redirect("/login?ReturnUrl=" + Uri.EscapeDataString(Request.Path));
        var u = await db.Users.AsNoTracking().SingleAsync(x => x.Id == me.Id);
        var settings = UserSettings2026Controller.Effective(u);
        var dark = Request.Query["theme"] == "dark" || (Request.Query["theme"] != "light" && settings["themeType"]?.GetValue<string>() != "Light"); // ?theme=dark|light overrides the account setting
        var classic = settings["accountTheme"]?.GetValue<string>() == "Classic" && await AppThemes.IsMember(db, me.Id);
        var html = System.IO.File.ReadAllText(Path.Combine(Dir, "studio.html"))
            .Replace("[[MODE]]", mode).Replace("[[THEME]]", dark ? "dark" : "light").Replace("[[SCENE]]", classic || Request.Query["scene"] == "classic" ? "classic" : "default")
            .Replace("[[CSRF]]", me.Csrf);
        // the script and stylesheet are requested by content hash, so no browser or edge cache can keep serving an older studio.js
        var build = Build();
        html = html.Replace("/avatar-studio/studio.js", "/avatar-studio/studio.js?v=" + build).Replace("/avatar-studio/studio.css", "/avatar-studio/studio.css?v=" + build)
            .Replace("</head>", "<meta name=\"studio-build\" content=\"" + build + "\"><script>console.info('avatar studio build " + build + "')</script></head>");
        Response.Headers.CacheControl = "no-store";
        return Content(html, "text/html; charset=utf-8");
    }

    [HttpGet("/avatar-studio/native")]
    [HttpGet("/avatar-studio/native/{resource}")]
    public async Task<IActionResult> Native(string? resource = null)
    {
        HttpContext.RequireUser();
        if ((resource ?? "") is not ("" or "shader" or "sky" or "brdf")) return NotFound();
        var result = await render.NativeResource(resource ?? "", Request.QueryString.Value ?? "");
        if (result is null) return StatusCode(503);
        Response.Headers.CacheControl = "private, max-age=300";
        if (string.IsNullOrEmpty(resource))
        {
            var html = System.Text.Encoding.UTF8.GetString(result.Value.Body)
                .Replace("/native/", "/avatar-studio/native/").Replace("/files/", "/thumbs/3d/");
            return Content(html, "text/html; charset=utf-8");
        }
        return File(result.Value.Body, result.Value.Type);
    }

    /// <summary>Everything both screens need in one call: the export (posed by ?emote= for the profile picture preview),
    /// the worn accessories with their refinement and bounds, the owned emotes and the saved profile picture settings.</summary>
    [HttpGet("/avatar-studio/api/state")]
    public async Task<IActionResult> State([FromQuery] long? emote, [FromQuery] bool preview = false)
    {
        var me = HttpContext.RequireUser();
        var (a, worn) = await AvatarRender.StateAsync(db, me.Id);
        long? emoteSource = null;
        if (emote is long eid)
            emoteSource = await db.UserAssets.AsNoTracking().Where(x => x.UserId == me.Id && x.CatalogItemId == eid && x.Item.AssetTypeId == 61).Select(x => x.Item.SourceAssetId).FirstOrDefaultAsync();
        if (emote is not null && emoteSource is null)
            return BadRequest(new { errors = new[] { new { code = 1, message = "This emote is unavailable or is not owned by you." } } });
        var export = await render.Studio(AvatarRender.Description(a, worn.Select(w => w.Item), metas: AvatarRender.Metas(worn)), emoteSource, preview);
        if (export is null) return StatusCode(503, new { errors = new[] { new { code = 0, message = "The avatar could not be loaded." } } });

        var rules = JsonNode.Parse(AvatarEditorApiController.RulesJson)!;
        var groups = (export["accessories"] as JsonArray ?? []).Where(x => x is not null).ToDictionary(x => x!["assetId"]!.GetValue<long>(), x => x!);
        var accessories = worn
            .Where(w => w.Item.SourceAssetId is long s && groups.ContainsKey(s) && AvatarEditorApiController.RefinementTypeName(w.Item.AssetTypeId) is not null)
            .Select(w =>
            {
                var typeName = AvatarEditorApiController.RefinementTypeName(w.Item.AssetTypeId)!;
                var g = groups[w.Item.SourceAssetId!.Value];
                return new
                {
                    id = w.Item.Id, name = w.Item.Name, assetTypeId = w.Item.AssetTypeId, typeName,
                    meta = w.Meta is null ? null : JsonNode.Parse(w.Meta),
                    lower = rules["accessoryRefinementLowerBounds"]![typeName], upper = rules["accessoryRefinementUpperBounds"]![typeName],
                    group = g["group"], attachWorld = g["attachWorld"], attach = g["attach"], @base = g["base"],
                };
            }).ToList();

        var emotes = await db.UserAssets.AsNoTracking().Where(x => x.UserId == me.Id && x.Item.AssetTypeId == 61)
            .OrderByDescending(x => x.Id).Select(x => new { id = x.CatalogItemId, name = x.Item.Name }).Distinct().Take(200).ToListAsync();

        return new JsonResult(new
        {
            userId = me.Id,
            avatarType = a.AvatarType,
            manifest = "/thumbs/3d/" + export["hash"]!.GetValue<string>(),
            cameras = export["cameras"],
            previews = export["previews"],
            accessories,
            anim = export["anim"],
            worn = worn.Select(w => new { id = w.Item.Id, meta = w.Meta is null ? null : JsonNode.Parse(w.Meta) }),
            emotes,
            thumbnailCustomizations = AvatarEditorApiController.ThumbnailCustomizationsOf(a),
        });
    }
}
