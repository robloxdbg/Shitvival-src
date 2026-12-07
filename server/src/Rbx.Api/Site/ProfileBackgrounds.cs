using System.Text.RegularExpressions;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;







public static partial class ProfileBackgrounds
{
    public const int AssetType = 92;
    
    const long ImageIds = 8_000_000_000_000_000;
    public static long ImageAssetId(long backgroundId) => ImageIds + backgroundId;
    public static bool IsImageAsset(long id) => id > ImageIds && id < 9_000_000_000_000_000;

    public static string ImageContentType(string path)
    {
        Span<byte> header = stackalloc byte[12];
        using var file = File.OpenRead(path);
        if (file.ReadAtLeast(header, header.Length, false) < header.Length) return "application/octet-stream";
        if (header[..4].SequenceEqual(new byte[] { 0x89, 0x50, 0x4e, 0x47 })) return "image/png";
        if (header[0] == 0xff && header[1] == 0xd8) return "image/jpeg";
        if (header[..4].SequenceEqual("RIFF"u8) && header[8..].SequenceEqual("WEBP"u8)) return "image/webp";
        return "application/octet-stream";
    }

    const int MaxImage = 12 * 1024 * 1024;

    [GeneratedRegex(@"<string name=""Name"">ImageId</string>\s*<int(?:64)? name=""Value"">(\d+)</int")]
    private static partial Regex ImageId();

    public static async Task StoreAsync(HttpClient http, CreatorStore store, CatalogItem item, Func<long, Task<byte[]?>>? resolveOriginal = null)
    {
        var source = item.SourceAssetId ?? throw new InvalidOperationException("This item was not copied from Roblox.");
        var picture = (resolveOriginal is null ? null : await resolveOriginal(source)) ?? await FromAsset(http, source)
            ?? throw new InvalidOperationException($"Original image unavailable for background {source}.");
        var image = ImageAssetId(item.Id);
        var model = $"""
            <roblox version="4"><Item class="Folder" referent="RBX0"><Properties><string name="Name">AvatarBackground</string></Properties>
            <Item class="IntValue" referent="RBX1"><Properties><string name="Name">ImageId</string><int64 name="Value">{image}</int64></Properties></Item></Item></roblox>
            """;
        Directory.CreateDirectory(Path.GetDirectoryName(CreatorUploadController.FileOf(store, image))!);
        await File.WriteAllBytesAsync(CreatorUploadController.FileOf(store, image), picture);
        await File.WriteAllTextAsync(CreatorUploadController.FileOf(store, item.Id), model);
    }

    
    static async Task<byte[]?> FromAsset(HttpClient http, long id)
    {
        var model = await Asset(http, id);
        if (model is null) return null;
        var match = ImageId().Match(System.Text.Encoding.UTF8.GetString(model));
        if (!match.Success || !long.TryParse(match.Groups[1].Value, out var image)) return null;
        var bytes = await Asset(http, image);
        return bytes is not null && IsPicture(bytes) ? bytes : null;
    }

    static async Task<byte[]?> Asset(HttpClient http, long id)
    {
        try
        {
            using var answer = System.Text.Json.JsonDocument.Parse(await http.GetStringAsync($"https://assetdelivery.roblox.com/v2/assetId/{id}"));
            return answer.RootElement.TryGetProperty("locations", out var l) && l.GetArrayLength() > 0
                ? await Download(http, l[0].GetProperty("location").GetString()) : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return null; }
    }

    static async Task<byte[]?> Download(HttpClient http, string? location)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || !url.Host.EndsWith(".rbxcdn.com")) return null;
        var bytes = await http.GetByteArrayAsync(url);
        if (bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b)
        {
            using var unpacked = new MemoryStream();
            using (var gzip = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress))
            {
                var buffer = new byte[81920]; int read;
                while ((read = await gzip.ReadAsync(buffer)) > 0) { unpacked.Write(buffer, 0, read); if (unpacked.Length > MaxImage) return null; }
            }
            bytes = unpacked.ToArray();
        }
        return bytes.Length <= MaxImage ? bytes : null;
    }

    static bool IsPicture(byte[] b) => b.Length > 8 && (b[0] == 0x89 && b[1] == 'P' || b[0] == 0xff && b[1] == 0xd8 || b[0] == 'R' && b[1] == 'I');
}
