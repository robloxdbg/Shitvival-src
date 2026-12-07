using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;

namespace Rbx.Api.Site;

[ApiController]
public class DeployController : ControllerBase
{
    static readonly Regex Artifact = new(@"^version-(?<hash>[0-9a-f]{16})-(?<name>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".zip"] = "application/zip",
        [".exe"] = "application/octet-stream",
        [".txt"] = "text/plain; charset=utf-8",
        [".json"] = "application/json",
        [".dll"] = "application/octet-stream",
    };

    readonly IConfiguration cfg;

    public DeployController(IConfiguration cfg) => this.cfg = cfg;

    string Root => cfg["Deploy:Root"] ?? @"C:\ryzon-local\deploy";

    bool SetupHost => (Request.Host.Host.StartsWith("setup.", StringComparison.OrdinalIgnoreCase) || Request.Host.Host.StartsWith("setup1.", StringComparison.OrdinalIgnoreCase));

    bool ClientDownloadsEnabled => cfg.GetValue("Deploy:ClientDownloads", true);

    IActionResult Fail(int code, string message)
    {
        Response.StatusCode = code;
        return new JsonResult(new { errors = new[] { new { code, message } } });
    }

    (string Version, string Hash)? Current()
    {
        var path = Path.Combine(Root, "current.json");
        if (!System.IO.File.Exists(path)) return null;
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
        var version = doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
        var upload = doc.RootElement.TryGetProperty("clientVersionUpload", out var u) ? u.GetString() ?? "" : "";
        var hash = upload.StartsWith("version-", StringComparison.OrdinalIgnoreCase) ? upload[8..] : "";
        return hash.Length == 0 ? null : (version, hash);
    }

    // ---- setup host: behaves like Roblox's setup.rbxcdn.com (S3 behind CloudFront), as measured against the real one ----
    // /version (+ QTStudio, mac/, channel/<name>/): "version-<16 hex>" as text/plain, 24 bytes, no newline, never cached.
    // /DeployHistory.txt: text/plain, no-cache.  version-<hash>-<name>: immutable artifacts, range requests, md5 ETag.
    // Anything else (including /, POST, unknown names): 403 application/xml S3 "AccessDenied" error.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Stamp, string Etag)> Etags = new();

    IActionResult S3Denied()
    {
        string Rand(int n, string alphabet) => new(Enumerable.Range(0, n).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
        Response.StatusCode = 403;
        var xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Error><Code>AccessDenied</Code><Message>Access Denied</Message><RequestId>"
            + Rand(16, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789") + "</RequestId><HostId>"
            + Convert.ToBase64String(RandomNumberGenerator.GetBytes(66)) + "</HostId></Error>";
        return Content(xml, "application/xml");
    }

    IActionResult Text(string body, string disposition)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(body);
        Response.Headers.CacheControl = "max-age=0, no-cache, no-store";
        Response.Headers.ContentDisposition = $"inline; filename={disposition}";
        Response.Headers.AcceptRanges = "bytes";
        Response.Headers.ETag = "\"" + Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant() + "\"";
        return File(bytes, "text/plain", enableRangeProcessing: true);
    }

    IActionResult Artifact_(string path, string servedName, bool versioned)
    {
        var info = new FileInfo(path);
        var key = path;
        var etag = Etags.AddOrUpdate(key, _ => (info.LastWriteTimeUtc, Md5(path)),
            (_, old) => old.Stamp == info.LastWriteTimeUtc ? old : (info.LastWriteTimeUtc, Md5(path))).Etag;
        var ext = Path.GetExtension(servedName);
        var exe = ext.Equals(".exe", StringComparison.OrdinalIgnoreCase);
        var type = exe ? "application/exe" : Types.TryGetValue(ext, out var t) ? t.Replace("; charset=utf-8", "") : "application/octet-stream";
        Response.Headers.CacheControl = versioned ? "public, max-age=31536000" : "no-cache";
        var forDownload = Request.Query.ContainsKey("dummyToken");
        if (exe) Response.Headers.ContentDisposition = forDownload ? "attachment; filename=\"ryzoninstaller.exe\"" : $"inline; filename={servedName}";
        return PhysicalFile(path, type, info.LastWriteTimeUtc, new Microsoft.Net.Http.Headers.EntityTagHeaderValue("\"" + etag + "\""), enableRangeProcessing: true);
    }

    static string Md5(string path)
    {
        using var f = System.IO.File.OpenRead(path);
        return Convert.ToHexString(MD5.HashData(f)).ToLowerInvariant();
    }

    // Unversioned names the bootstrapper chain asks for; both the Roblox and the Ryzon spellings resolve to the published files
    static readonly Dictionary<string, string> Unversioned = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RobloxPlayerInstaller.exe"] = "RyzonPlayerInstaller.exe", ["RyzonPlayerInstaller.exe"] = "RyzonPlayerInstaller.exe",
        ["RobloxPlayerLauncher.exe"] = "RyzonPlayerLauncher.exe", ["RyzonPlayerLauncher.exe"] = "RyzonPlayerLauncher.exe",
    };

    [HttpGet("/_h/setup/version", Order = -100)]
    [HttpGet("/_h/setup/versionQTStudio", Order = -100)]
    [HttpGet("/_h/setup/mac/version", Order = -100)]
    [HttpGet("/_h/setup/mac/versionQTStudio", Order = -100)]
    [HttpGet("/_h/setup/channel/{channel}/version", Order = -100)]
    [HttpGet("/_h/setup/channel/{channel}/versionQTStudio", Order = -100)]
    [HttpGet("/_h/setup/mac/channel/{channel}/version", Order = -100)]
    [HttpGet("/_h/setup/mac/channel/{channel}/versionQTStudio", Order = -100)]
    public IActionResult Version()
    {
        if (!SetupHost || Current() is not { } cur) return S3Denied();
        return Text("version-" + cur.Hash, Path.GetFileName(Request.Path.Value!));
    }

    [HttpGet("/_h/setup/DeployHistory.txt", Order = -100)]
    public IActionResult DeployHistory()
    {
        if (!SetupHost) return S3Denied();
        var path = Path.Combine(Root, "DeployHistory.txt");
        if (System.IO.File.Exists(path)) { Response.Headers.CacheControl = "no-cache"; return PhysicalFile(path, "text/plain", enableRangeProcessing: true); }
        if (Current() is not { } cur) return S3Denied();
        var parts = cur.Version.Split('.');
        var file = parts.Length == 4 ? $"{parts[0]}, {parts[1]}, {parts[2]}, {parts[3]}" : cur.Version;
        var at = DateTime.UtcNow.ToString("M/d/yyyy h:mm:ss tt", System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers.CacheControl = "no-cache";
        return Content($"New WindowsPlayer version-{cur.Hash} at {at}, file version: {file}, git hash: {cur.Version} ...\r\n", "text/plain");
    }

    [HttpGet("/_h/setup/v2/client-version/WindowsPlayer", Order = -100)]
    [HttpGet("/_h/setup/v2/client-version/WindowsStudio64", Order = -100)]
    public IActionResult ClientVersion()
    {
        if (!SetupHost) return Fail(404, "Not found.");
        var path = Path.Combine(Root, "current.json");
        if (!System.IO.File.Exists(path)) return Fail(404, "No deployment is published.");
        Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        return PhysicalFile(path, "application/json");
    }

    [HttpGet("/_h/setup/{file}", Order = -100)]
    [HttpGet("/_h/setup/channel/{channel}/{file}", Order = -100)]
    public IActionResult File(string file)
    {
        if (!SetupHost) return S3Denied();

        if (!ClientDownloadsEnabled && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return S3Denied();

        if (Unversioned.TryGetValue(file, out var published))
        {
            if (Current() is not { } cur) return S3Denied();
            var target = Path.Combine(Root, cur.Hash, $"version-{cur.Hash}-{published}");
            return System.IO.File.Exists(target) ? Artifact_(target, file, false) : S3Denied();
        }

        var m = Artifact.Match(file);
        if (!m.Success) return S3Denied();
        var hash = m.Groups["hash"].Value.ToLowerInvariant();
        var path = Path.Combine(Root, hash, file);
        var name = m.Groups["name"].Value;
        if (!System.IO.File.Exists(path)) return S3Denied();
        return Artifact_(path, name, true);
    }

    [Route("/_h/setup/{**rest}", Order = -90)]
    public IActionResult Anything() => S3Denied();

    // The real setup host answers 403 at its root
    [HttpGet("/_h/setup", Order = -100)]
    public IActionResult Index() => S3Denied();

    [HttpGet("/download/client", Order = -100)]
    public IActionResult DownloadClient()
    {
        var cur = Current();
        if (cur is null) return Fail(404, "No deployment is published.");

        if (!ClientDownloadsEnabled) return Fail(503, "The client installer is temporarily unavailable.");

        var name = $"version-{cur.Value.Hash}-RyzonPlayerInstaller.exe";
        if (!System.IO.File.Exists(Path.Combine(Root, cur.Value.Hash, name))) return Fail(404, "Installer not published.");

        var token = "R" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5));
        return Redirect($"https://setup.ryzon.wtf/{name}?dummyToken={token}");
    }
}
