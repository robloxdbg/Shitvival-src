using System.Buffers.Binary;
using System.Security;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class CreatorUploadController(AppDb db, CreatorStore store, IConfiguration config) : ControllerBase
{
    const long MaxBytes = 20 * 1024 * 1024;
    const int MaxPerDay = 50;

    static readonly Dictionary<string, int> Kinds = new() { ["TShirt"] = 2, ["Shirt"] = 11, ["Pants"] = 12, ["Decal"] = 13, ["Audio"] = 3, ["Model"] = 10 };

    public static string FileOf(CreatorStore store, long id) => Path.Combine(store.Root, "assets", id.ToString());

    async Task Save(long id, byte[] bytes)
    {
        var render = config["Render:CacheDir"] ?? Path.Combine(config["Pages:Root"] ?? AppContext.BaseDirectory, "..", "render", "cache");
        foreach (var path in new[] { FileOf(store, id), Path.Combine(render, "local", id + ".bin") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await System.IO.File.WriteAllBytesAsync(path, bytes);
        }
    }

    static bool Has(byte[] b, int at, string text) => b.Length >= at + text.Length && Encoding.Latin1.GetString(b, at, text.Length) == text;

    static void Validate(string kind, byte[] b)
    {
        if (kind is "Shirt" or "Pants" or "TShirt" or "Decal")
        {
            if (b.Length < 24 || !Has(b, 1, "PNG")) throw ApiException.BadRequest(2, "Upload a PNG image.");
            int w = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(16)), h = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(20));
            if (w is < 1 or > 4096 || h is < 1 or > 4096) throw ApiException.BadRequest(3, "The image is limited to 4096 × 4096.");
            if (kind is "Shirt" or "Pants" && (w != 585 || h != 559)) throw ApiException.BadRequest(4, "Shirts and pants use the 585 × 559 template.");
        }
        else if (kind == "Audio")
        {
            if (!(Has(b, 0, "OggS") || Has(b, 0, "ID3") || Has(b, 0, "RIFF") || b.Length > 2 && b[0] == 0xff && (b[1] & 0xe0) == 0xe0))
                throw ApiException.BadRequest(5, "Upload an MP3, OGG or WAV file.");
        }
        else if (!Has(b, 0, "<roblox")) throw ApiException.BadRequest(6, "Upload a .rbxm or .rbxmx model.");
    }

    [HttpPost("/creator-hub/api/uploads")]
    [RequestSizeLimit(MaxBytes + 65536)]
    public async Task<object> Upload([FromForm] string? kind, [FromForm] string? name, [FromForm] string? description, IFormFile? file)
    {
        var me = HttpContext.RequireUser();
        if (file is null || file.Length is 0 or > MaxBytes) throw ApiException.BadRequest(8, "Choose a file of up to 20 MB.");
        var memory = new MemoryStream(); await file.CopyToAsync(memory);
        var (id, image) = await Create(me.Id, kind, name, description, memory.ToArray());
        return new { id, imageId = image };
    }

    async Task<(long Id, long? ImageId)> Create(long userId, string? kind, string? name, string? description, byte[] bytes)
    {
        if (kind is null || !Kinds.TryGetValue(kind, out var type)) throw ApiException.BadRequest(1, "Unknown asset type: " + kind);
        name = (name ?? "").Trim(); description = (description ?? "").Trim();
        if (name.Length is < 1 or > 50 || description.Length > 1000) throw ApiException.BadRequest(7, "Give a name of up to 50 characters.");
        var since = DateTime.UtcNow.AddDays(-1);
        if (await db.CatalogItems.CountAsync(i => i.Source == RowSource.User && i.CreatorType == CreatorType.User && i.CreatorTargetId == userId && i.CreatedAt > since) >= MaxPerDay)
            throw ApiException.Conflict(9, "You have reached today's upload limit.");
        Validate(kind, bytes);

        CatalogItem Row(int assetType, string title) => new()
        {
            ItemType = ItemType.Asset, AssetTypeId = assetType, Name = title, Description = description, CreatorType = CreatorType.User,
            CreatorTargetId = userId, IsForSale = false, Source = RowSource.User,
        };

        long? image = null;
        if (kind is "Shirt" or "Pants" or "TShirt" or "Decal")
        {
            var picture = Row(1, name);
            db.CatalogItems.Add(picture); await db.SaveChangesAsync();
            picture.SourceAssetId = picture.Id; await db.SaveChangesAsync();
            await Save(picture.Id, bytes);
            image = picture.Id;
        }
        var item = Row(type, name);
        db.CatalogItems.Add(item); await db.SaveChangesAsync();
        item.SourceAssetId = item.Id;
        if (image is not null)
        {
            // Clothing goes through the admin panel's asset review: hidden (taken down) and not owned until a moderator approves it.
            item.TakenDownAt = DateTime.UtcNow; item.TakedownReason = "Pending review";
            db.UgcSubmissions.Add(new UgcSubmission
            {
                UserId = userId, Method = "Clothing", AssetTypeId = type, Name = name, Description = description, CatalogItemId = item.Id,
                TemplateJson = System.Text.Json.JsonSerializer.Serialize(new { assetIds = new[] { image }, kind }),
            });
        }
        else db.UserAssets.Add(new UserAsset { UserId = userId, CatalogItemId = item.Id, Acquisition = AcquisitionKind.CreatorCopy });
        await db.SaveChangesAsync();
        if (image is { } picked)
        {
            var (cls, property) = kind switch { "Shirt" => ("Shirt", "ShirtTemplate"), "Pants" => ("Pants", "PantsTemplate"), "TShirt" => ("ShirtGraphic", "Graphic"), _ => ("Decal", "Texture") };
            bytes = Encoding.UTF8.GetBytes($"<roblox version=\"4\"><Item class=\"{cls}\" referent=\"RBX0\"><Properties><string name=\"Name\">{SecurityElement.Escape(name)}</string>" +
                $"<Content name=\"{property}\"><url>rbxassetid://{picked}</url></Content></Properties></Item></roblox>");
        }
        await Save(item.Id, bytes);
        return (item.Id, image);
    }

    // ---- The Creator Hub's own "Upload Asset" page (Open Cloud style create + operation polling) --------------------

    static string NativeKind(string? t) => (t ?? "").ToLowerInvariant() switch
    {
        "classicpantsasset" or "classicpants" or "pants" => "Pants", "classicshirts" or "shirt" => "Shirt", "classictshirts" or "tshirt" => "TShirt",
        "decal" => "Decal", "audio" => "Audio", "model" => "Model", _ => t ?? "",
    };

    [HttpPost("/_h/apis/assets/user-auth/v1/assets")]
    [RequestSizeLimit(MaxBytes + 65536)]
    public async Task<object> NativeCreate([FromForm] string request, IFormFile fileContent)
    {
        var me = HttpContext.RequireUser();
        System.Text.Json.JsonElement r;
        try { r = System.Text.Json.JsonDocument.Parse(request).RootElement; } catch { throw ApiException.BadRequest(1, "Invalid request."); }
        string? Str(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
        if (fileContent is null || fileContent.Length is 0 or > MaxBytes) throw ApiException.BadRequest(8, "Choose a file of up to 20 MB.");
        var memory = new MemoryStream(); await fileContent.CopyToAsync(memory);
        var (id, _) = await Create(me.Id, NativeKind(Str("assetType")), Str("displayName"), Str("description"), memory.ToArray());
        return new { path = "operations/c" + id, done = false };
    }

    [HttpGet("/_h/apis/assets/user-auth/v1/operations/{operationId}")]
    public async Task<object> NativeOperation(string operationId)
    {
        var me = HttpContext.RequireUser();
        if (!operationId.StartsWith('c') || !long.TryParse(operationId.AsSpan(1), out var id)) throw ApiException.NotFound("Operation not found.");
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id && i.CreatorType == CreatorType.User && i.CreatorTargetId == me.Id)
            ?? throw ApiException.NotFound("Operation not found.");
        return new
        {
            path = "operations/" + operationId, done = true,
            response = new { path = "assets/" + id, assetId = id.ToString(), displayName = item.Name, description = item.Description, revisionId = "1", revisionCreateTime = item.CreatedAt },
        };
    }

    [HttpGet("/_h/apis/assets/user-auth/v1/assets/{assetId:long}")]
    public async Task<object> NativeAsset(long assetId)
    {
        var me = HttpContext.RequireUser();
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == assetId && i.CreatorType == CreatorType.User && i.CreatorTargetId == me.Id)
            ?? throw ApiException.NotFound("Asset not found.");
        return new { path = "assets/" + assetId, assetId = assetId.ToString(), displayName = item.Name, description = item.Description, revisionId = "1" };
    }

    [HttpPatch("/creator-hub/api/assets/{id:long}")]
    public async Task<object> Sale(long id, [FromBody] System.Text.Json.JsonElement body)
    {
        var me = HttpContext.RequireUser();
        var item = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == id && i.CreatorType == CreatorType.User && i.CreatorTargetId == me.Id)
            ?? throw ApiException.NotFound("Item not found.");
        var forSale = body.TryGetProperty("forSale", out var s) && s.ValueKind == System.Text.Json.JsonValueKind.True;
        long price = body.TryGetProperty("price", out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Number && p.TryGetInt64(out var n) ? n : 0;
        if (forSale && price is < 0 or > 1_000_000_000) throw ApiException.BadRequest(10, "Invalid price.");
        item.IsForSale = forSale; item.PriceRobux = forSale ? price : null; item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return new { ok = true };
    }
}
