using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
[AllowModeratedAccount]
public class CdnController(IHttpClientFactory http, IConfiguration cfg, ILogger<CdnController> log) : ControllerBase
{
    static readonly HashSet<string> Hosts = ["js", "css", "static", "images"];
    
    static readonly HashSet<string> RobloxStaticHosts = ["www-assets", "cms-media"];

    [HttpGet("/cdn/{h}/{**path}")]
    public async Task<IActionResult> Get(string h, string path)
    {
        if (path.Split('/').Any(seg => seg == ".." || seg == ".")) return NotFound();
        if (h == "js" && path == "edb18e0e9db6584e6f19ac8e9aafde8d9ee449143717dbb22477e0bbea22e992-ReactChat.js")
            return Redirect("/brand/ReactChat.ryzon.js?v=" + LocaleHtmlMiddleware.BundlePatchVersion);
        if (RobloxStaticHosts.Contains(h)) return await Serve(h, path, $"https://{h}.roblox.com/{path}{Request.QueryString}");
        if (!Hosts.Contains(h)) return NotFound();
        return await Serve(h, path, $"https://{h}.rbxcdn.com/{path}{Request.QueryString}");
    }

    
    [HttpGet("/js/{**path}")]
    public Task<IActionResult> OwnJs(string path) => OwnStatic("js", path);
    [HttpGet("/css/{**path}")]
    public Task<IActionResult> OwnCss(string path) => OwnStatic("css", path);
    [HttpGet("/worker-resources/{**path}")]
    public Task<IActionResult> OwnWorkers(string path) => OwnStatic("worker-resources", path);

    
    [HttpGet("/images/{**path}")]
    public Task<IActionResult> StaticImages(string path) =>
        path.Split('/').Any(seg => seg == ".." || seg == ".") ? Task.FromResult<IActionResult>(NotFound()) : Serve("static", "images/" + path, $"https://static.rbxcdn.com/images/{path}");

    [HttpGet("/_h/translations-cdn/{version:int}/latest/{locale}/{resource}.json")]
    public Task<IActionResult> Translations(int version, string locale, string resource)
    {
        if (version != 10 || !System.Text.RegularExpressions.Regex.IsMatch(locale, @"^[a-z]{2}_[a-z]{2}$")
            || !System.Text.RegularExpressions.Regex.IsMatch(resource, @"^[A-Za-z][A-Za-z0-9.]+$"))
            return Task.FromResult<IActionResult>(NotFound());
        var path = $"{version}/latest/{locale}/{resource}.json";
        return Serve("translations-cdn", path, "https://translations-cdn.roblox.com/" + path);
    }

    async Task<IActionResult> OwnStatic(string area, string path)
    {
        if (path.Split('/').Any(seg => seg == ".." || seg == ".")) return NotFound();
        return await Serve("www", area + "/" + path, $"https://www.roblox.com/{area}/{path}{Request.QueryString}");
    }

    async Task<IActionResult> Serve(string h, string path, string upstream)
    {
        var dir = cfg["Pages:CacheDir"] ?? Path.Combine(cfg["Pages:Root"] ?? AppContext.BaseDirectory, "cache");
        
        var query = string.Join("&", Request.Query.SelectMany(kv => kv.Value.Select(v => kv.Key + "=" + v)).Where(x => !x.StartsWith("v=")));
        var suffix = query.Length > 0 ? "?" + query : "";
        
        
        var qs = Request.QueryString.ToString();
        if (qs.Length > 0) upstream = upstream.Replace(qs, suffix);
        var cacheVersion = h == "js" && path.EndsWith("-PrivateMessage.js", StringComparison.Ordinal) ? "#system-mark-v1" : h == "js" && path.EndsWith("-RobuxRedesign.js", StringComparison.Ordinal) ? "#ryzon-economy-v2" : "";
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(h + "/" + path + suffix + cacheVersion)));
        var body = Path.Combine(dir, key + ".bin"); var meta = Path.Combine(dir, key + ".type");
        var archived = Path.Combine(cfg["Pages:Root"] ?? AppContext.BaseDirectory, "archived-static", h, path);
        if (!System.IO.File.Exists(body) && System.IO.File.Exists(archived) && !path.Split('/').Any(seg => seg == ".." || seg == "."))
        {
            new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider().TryGetContentType(archived, out var ct);
            ct ??= "application/octet-stream";
            if (!SiteRewrite.IsText(ct)) return PhysicalFile(archived, ct);

            var text = ChromeTrim.Apply(SiteRewrite.Text(await System.IO.File.ReadAllTextAsync(archived)), ct);
            Response.Headers.CacheControl = "no-cache";
            return Content(text, ct);
        }
        if (!System.IO.File.Exists(body))
        {
            Directory.CreateDirectory(dir);
            using var res = await http.CreateClient("cdn").GetAsync(upstream);
            if (!res.IsSuccessStatusCode)
            {   
                log.LogWarning("cdn {H}/{P} -> {S}", h, path, (int)res.StatusCode); return StatusCode((int)res.StatusCode);
            }
            var type = res.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            var bytes = await res.Content.ReadAsByteArrayAsync();
            if (SiteRewrite.IsText(type)) bytes = Encoding.UTF8.GetBytes(SiteRewrite.Text(Encoding.UTF8.GetString(bytes)));
            await System.IO.File.WriteAllBytesAsync(body + ".tmp", bytes); System.IO.File.Move(body + ".tmp", body, true);
            await System.IO.File.WriteAllTextAsync(meta, type);
        }
        var ctype = await System.IO.File.ReadAllTextAsync(meta);
        
        if (SiteRewrite.IsText(ctype))
        {
            // Apply current site copy to previously cached localization bundles too.
            var cached = await System.IO.File.ReadAllTextAsync(body);
            var branded = ChromeTrim.Apply(SiteRewrite.LatePatches(cached.Replace("New on Roblox", "New on Ryzon")), ctype);
            if (branded != cached) { Response.Headers.CacheControl = "no-cache"; return Content(branded, ctype); }
            var etag = "\"" + Convert.ToHexString(SHA256.HashData(await System.IO.File.ReadAllBytesAsync(body)))[..32] + "\"";
            Response.Headers.ETag = etag;
            Response.Headers.CacheControl = "public, max-age=60, stale-while-revalidate=600";

            if (Request.Headers.IfNoneMatch.ToString() == etag) return StatusCode(StatusCodes.Status304NotModified);
        }
        else Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return PhysicalFile(body, ctype);
    }
}
