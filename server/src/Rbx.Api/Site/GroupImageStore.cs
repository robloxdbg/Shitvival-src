using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






public class GroupImageStore(IConfiguration cfg)
{
    public const long MaxBytes = 5 * 1024 * 1024; 
    
    public static readonly (int W, int H)[] CoverSizes = [(720, 228), (1440, 456)];

    public string Dir => Path.Combine(cfg["Uploads:Dir"] ?? Path.Combine(AppContext.BaseDirectory, "uploads"), "group-images");

    public record Probe(string Extension, string ContentType, int Width, int Height);

    
    public static Probe? Inspect(ReadOnlySpan<byte> b)
    {
        
        if (b.Length >= 24 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) && b.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            var w = BinaryPrimitives.ReadInt32BigEndian(b.Slice(16, 4)); var h = BinaryPrimitives.ReadInt32BigEndian(b.Slice(20, 4));
            return w > 0 && h > 0 ? new Probe(".png", "image/png", w, h) : null;
        }
        
        if (b.Length >= 4 && b[0] == 0xFF && b[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < b.Length)
            {
                if (b[i] != 0xFF) return null;
                var marker = b[i + 1];
                if (marker == 0xD8 || marker is >= 0xD0 and <= 0xD7 || marker == 0x01) { i += 2; continue; }
                var len = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 2, 2));
                if (marker is >= 0xC0 and <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                {
                    var h = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 5, 2)); var w = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(i + 7, 2));
                    return w > 0 && h > 0 ? new Probe(".jpg", "image/jpeg", w, h) : null;
                }
                if (len < 2) return null;
                i += 2 + len;
            }
        }
        return null;
    }

    
    public static async Task<(byte[] Bytes, Probe Probe)> ReadAsync(IFormFile file, GroupImageKind kind)
    {
        var label = kind == GroupImageKind.Emblem ? "Emblem" : "Cover photo";
        if (file.Length == 0 || file.Length > MaxBytes) throw ApiException.BadRequest(31, $"{label} must be an image of at most 5 MB.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        var probe = Inspect(bytes) ?? throw ApiException.BadRequest(32, $"{label} must be a PNG or JPEG image.");
        if (kind == GroupImageKind.Cover && !CoverSizes.Contains((probe.Width, probe.Height)))
            throw ApiException.BadRequest(33, "Cover photo must be one of the available dimensions: 720x228, 1440x456.");
        return (bytes, probe);
    }

    
    public async Task<GroupImage> StoreAsync(AppDb db, long groupId, long userId, GroupImageKind kind, byte[] bytes, Probe probe)
    {
        Directory.CreateDirectory(Dir);
        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + probe.Extension;
        await File.WriteAllBytesAsync(Path.Combine(Dir, name), bytes);
        var img = new GroupImage { GroupId = groupId, Kind = kind, FileName = name, ContentType = probe.ContentType, Width = probe.Width, Height = probe.Height, UploadedByUserId = userId, Status = ReviewStatus.Pending };
        db.GroupImages.Add(img);
        return img;
    }

    
    // Thumbnail asset IDs for reviewed covers occupy a separate range from catalog and uploaded assets.
    public const long EmblemAssetBase = 6_000_000_000_000_000;
    const long CoverAssetBase = 7_000_000_000_000_000;
    const long CoverAssetEnd = 8_000_000_000_000_000;

    public static Task<long?> CoverAssetIdAsync(AppDb db, long groupId) =>
        db.GroupImages.AsNoTracking().Where(i => i.GroupId == groupId && i.Kind == GroupImageKind.Cover && i.Status == ReviewStatus.Approved)
            .OrderByDescending(i => i.ReviewedAt).ThenByDescending(i => i.Id)
            .Select(i => (long?)(i.Id + CoverAssetBase)).FirstOrDefaultAsync();

    public static async Task<Dictionary<long, string>> CoverThumbnailsAsync(AppDb db, IEnumerable<long> assetIds)
    {
        var requested = assetIds.Where(id => id > EmblemAssetBase && id < CoverAssetEnd).Distinct().ToList();
        var coverIds = requested.Where(id => id > CoverAssetBase).Select(id => id - CoverAssetBase).ToList();
        var emblemIds = requested.Where(id => id < CoverAssetBase).Select(id => id - EmblemAssetBase).ToList();
        if (requested.Count == 0) return [];
        var rows = await db.GroupImages.AsNoTracking().Where(i => i.Status == ReviewStatus.Approved
            && (i.Kind == GroupImageKind.Cover && coverIds.Contains(i.Id) || i.Kind == GroupImageKind.Emblem && emblemIds.Contains(i.Id)))
            .Select(i => new { i.Id, i.Kind, i.FileName }).ToListAsync();
        return rows.ToDictionary(i => i.Id + (i.Kind == GroupImageKind.Cover ? CoverAssetBase : EmblemAssetBase), i => "/group-images/" + i.FileName);
    }

    public static async Task<Dictionary<long, (string? Url, bool Pending)>> CurrentAsync(AppDb db, GroupImageKind kind, IEnumerable<long> groupIds)
    {
        var ids = groupIds.Distinct().ToList();
        var rows = await db.GroupImages.AsNoTracking().Where(x => ids.Contains(x.GroupId) && x.Kind == kind && x.Status != ReviewStatus.Rejected)
            .Select(x => new { x.GroupId, x.FileName, x.Status, x.ReviewedAt, x.Id }).ToListAsync();
        return ids.ToDictionary(id => id, id =>
        {
            var approved = rows.Where(r => r.GroupId == id && r.Status == ReviewStatus.Approved).OrderByDescending(r => r.ReviewedAt).ThenByDescending(r => r.Id).FirstOrDefault();
            return approved is not null ? ("/group-images/" + approved.FileName, false) : ((string?)null, rows.Any(r => r.GroupId == id));
        });
    }
}
