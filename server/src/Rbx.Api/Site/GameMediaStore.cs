using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// An experience's thumbnail gallery: uploaded PNG/JPEG images and YouTube videos. Images are files under
// <Uploads:Dir>/game-media, served at /game-media/<file>; the game page's carousel asks for them as asset
// thumbnails, so each image has an asset id in its own range. A video's thumbnail is YouTube's still frame.
public partial class GameMediaStore(IConfiguration cfg)
{
    public const int MaxItems = 10;
    public const long AssetBase = 8_100_000_000_000_000;
    const long AssetEnd = 8_200_000_000_000_000;

    public string Dir => Path.Combine(cfg["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"), "game-media");

    public static string? ImageUrl(GameMedia m) => m.Kind switch
    {
        GameMediaKind.Image => "/game-media/" + m.FileName,
        GameMediaKind.YouTubeVideo => $"https://i.ytimg.com/vi/{m.VideoId}/hqdefault.jpg",
        _ => null,
    };

    public static long AssetId(GameMedia m) => AssetBase + m.Id;

    public static Task<List<GameMedia>> ForAsync(AppDb db, long experienceId) =>
        db.GameMedia.AsNoTracking().Where(m => m.ExperienceId == experienceId).OrderBy(m => m.Position).ThenBy(m => m.Id).ToListAsync();

    public static async Task<Dictionary<long, List<GameMedia>>> ForAsync(AppDb db, IEnumerable<long> experienceIds)
    {
        var ids = experienceIds.Distinct().ToList();
        var rows = await db.GameMedia.AsNoTracking().Where(m => ids.Contains(m.ExperienceId)).OrderBy(m => m.Position).ThenBy(m => m.Id).ToListAsync();
        return ids.ToDictionary(id => id, id => rows.Where(r => r.ExperienceId == id).ToList());
    }

    // Image URLs for asset-thumbnail requests whose id is in the gallery range.
    public static async Task<Dictionary<long, string>> AssetThumbnailsAsync(AppDb db, IEnumerable<long> assetIds)
    {
        var ids = assetIds.Where(id => id > AssetBase && id < AssetEnd).Select(id => id - AssetBase).Distinct().ToList();
        if (ids.Count == 0) return [];
        var rows = await db.GameMedia.AsNoTracking().Where(m => ids.Contains(m.Id)).ToListAsync();
        return rows.ToDictionary(AssetId, m => ImageUrl(m)!);
    }

    // youtu.be/<id>, youtube.com/watch?v=<id>, /embed/<id>, /shorts/<id>, /live/<id> or the bare 11-character id.
    public static string? YouTubeId(string? input)
    {
        var s = (input ?? "").Trim();
        if (BareId().IsMatch(s)) return s;
        if (!Uri.TryCreate(s.Contains("://") ? s : "https://" + s, UriKind.Absolute, out var uri)) return null;
        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.")) host = host[4..];
        if (host.StartsWith("m.")) host = host[2..];
        string? id = null;
        if (host == "youtu.be") id = uri.AbsolutePath.Trim('/').Split('/')[0];
        else if (host is "youtube.com" or "music.youtube.com" or "youtube-nocookie.com")
        {
            var parts = uri.AbsolutePath.Trim('/').Split('/');
            if (parts[0] == "watch")
                id = System.Web.HttpUtility.ParseQueryString(uri.Query)["v"];
            else if (parts.Length >= 2 && parts[0] is "embed" or "shorts" or "live" or "v")
                id = parts[1];
        }
        return id is not null && BareId().IsMatch(id) ? id : null;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex BareId();

    public async Task<GameMedia> StoreImageAsync(AppDb db, long experienceId, long userId, IFormFile file, string? title)
    {
        if (file.Length == 0 || file.Length > GroupImageStore.MaxBytes) throw ApiException.BadRequest(41, "Thumbnails must be an image of at most 5 MB.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        var probe = GroupImageStore.Inspect(bytes) ?? throw ApiException.BadRequest(42, "Thumbnails must be a PNG or JPEG image.");
        Directory.CreateDirectory(Dir);
        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + probe.Extension;
        await File.WriteAllBytesAsync(Path.Combine(Dir, name), bytes);
        return await AddAsync(db, new GameMedia
        {
            ExperienceId = experienceId, Kind = GameMediaKind.Image, FileName = name, ContentType = probe.ContentType,
            Title = Clip(title), UploadedByUserId = userId,
        });
    }

    public async Task<GameMedia> AddVideoAsync(AppDb db, long experienceId, long userId, string? url, string? title)
    {
        var id = YouTubeId(url) ?? throw ApiException.BadRequest(43, "That is not a YouTube video link.");
        if (await db.GameMedia.AnyAsync(m => m.ExperienceId == experienceId && m.VideoId == id))
            throw ApiException.Conflict(44, "That video is already in the gallery.");
        return await AddAsync(db, new GameMedia
        {
            ExperienceId = experienceId, Kind = GameMediaKind.YouTubeVideo, VideoId = id, Title = Clip(title), UploadedByUserId = userId,
        });
    }

    static string Clip(string? s) { s = (s ?? "").Trim(); return s.Length > 100 ? s[..100] : s; }

    static async Task<GameMedia> AddAsync(AppDb db, GameMedia m)
    {
        var existing = await db.GameMedia.Where(x => x.ExperienceId == m.ExperienceId).Select(x => (int?)x.Position).ToListAsync();
        if (existing.Count >= MaxItems) throw ApiException.Conflict(45, $"An experience can have at most {MaxItems} thumbnails.");
        m.Position = (existing.Max() ?? -1) + 1;
        db.GameMedia.Add(m);
        await db.SaveChangesAsync();
        return m;
    }

    public void DeleteFile(GameMedia m)
    {
        if (m.FileName is null) return;
        try { File.Delete(Path.Combine(Dir, m.FileName)); } catch (IOException) { }
    }
}
