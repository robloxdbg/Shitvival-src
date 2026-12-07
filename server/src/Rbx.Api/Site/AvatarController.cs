using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;


[ApiController]
public partial class AvatarController(AppDb db, AvatarRender render) : ControllerBase
{
    internal static readonly Dictionary<int, string> TypeNames = new()
    {
        [1] = "Image", [2] = "TShirt", [3] = "Audio", [10] = "Model", [13] = "Decal", [8] = "Hat", [11] = "Shirt", [12] = "Pants", [17] = "Head", [18] = "Face", [19] = "Gear", [27] = "Torso", [28] = "RightArm",
        [29] = "LeftArm", [30] = "LeftLeg", [31] = "RightLeg", [41] = "HairAccessory", [42] = "FaceAccessory", [43] = "NeckAccessory",
        [44] = "ShoulderAccessory", [45] = "FrontAccessory", [46] = "BackAccessory", [47] = "WaistAccessory", [79] = "DynamicHead",
        [48] = "ClimbAnimation", [49] = "DeathAnimation", [50] = "FallAnimation", [51] = "IdleAnimation", [52] = "JumpAnimation", [53] = "RunAnimation",
        [54] = "SwimAnimation", [55] = "WalkAnimation", [56] = "PoseAnimation", [61] = "EmoteAnimation", [64] = "TShirtAccessory", [65] = "ShirtAccessory",
        [66] = "PantsAccessory", [67] = "JacketAccessory", [68] = "SweaterAccessory", [69] = "ShortsAccessory", [70] = "LeftShoeAccessory",
        [71] = "RightShoeAccessory", [72] = "DressSkirtAccessory", [76] = "EyebrowAccessory", [77] = "EyelashAccessory", [78] = "MoodAnimation",
    };

    [HttpGet("/_h/avatar/v1/users/{id:long}/avatar")]
    public async Task<object> Avatar(long id)
    {
        var (a, worn) = await AvatarRender.StateAsync(db, id);
        var (shirt, pants) = AvatarRender.DefaultClothing(a, worn.Select(w => w.Item));
        var dressed = new[] { (Id: shirt, Type: 11), (Id: pants, Type: 12) }.Where(d => d.Id is not null).Select(d => (Id: d.Id!.Value, d.Type));
        return new
        {
            scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
            playerAvatarType = a.AvatarType,
            bodyColors = new
            {
                headColorId = a.HeadColorId, torsoColorId = a.TorsoColorId, rightArmColorId = a.RightArmColorId,
                leftArmColorId = a.LeftArmColorId, rightLegColorId = a.RightLegColorId, leftLegColorId = a.LeftLegColorId,
            },
            // default shirt and pants ride along in `assets` so a game server that only reads that list still dresses the avatar
            assets = worn.Select(w => new { id = w.Item.Id, name = w.Item.Name, assetType = new { id = w.Item.AssetTypeId, name = TypeNames.GetValueOrDefault(w.Item.AssetTypeId, "Unknown") }, currentVersionId = 0 })
                .Concat(dressed.Select(d => new { id = d.Id, name = d.Type == 11 ? "Default Shirt" : "Default Pants", assetType = new { id = d.Type, name = d.Type == 11 ? "Shirt" : "Pants" }, currentVersionId = 0 })),
            defaultShirtApplied = shirt is not null, defaultPantsApplied = pants is not null, emotes = Array.Empty<object>(),
        };
    }

    [HttpGet("/_h/avatar/v1/users/{id:long}/currently-wearing")]
    public async Task<object> CurrentlyWearing(long id) =>
        new { assetIds = await db.UserWornItems.AsNoTracking().Where(w => w.UserId == id).OrderBy(w => w.CatalogItemId).Select(w => w.CatalogItemId).ToListAsync() };

    

    [HttpGet("/_h/thumbnails/v1/users/avatar-3d")]
    public async Task<object> Avatar3d([FromQuery] long userId)
    {
        var url = await db.Users.AnyAsync(u => u.Id == userId) ? await render.Avatar3dUrl(db, userId) : null;
        return new { targetId = userId, state = url is null ? "Error" : "Completed", imageUrl = url, version = "TN3" };
    }

    [HttpGet("/_h/thumbnails/v1/users/avatar")]
    [HttpGet("/_h/thumbnails/v1/users/avatar-bust")]
    [HttpGet("/_h/thumbnails/v1/users/avatar-headshot")]
    public async Task<object> Avatar2d([FromQuery] string? userIds, [FromQuery] string? size)
    {
        var type = Request.Path.Value!.EndsWith("avatar") ? "Avatar" : "AvatarHeadshot";
        var ids = Ids(userIds);
        var known = await db.Users.Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var data = new List<object>();
        foreach (var id in ids)
        {
            var url = known.Contains(id) ? await render.Avatar2dUrl(db, id, type, AvatarRender.Size(size)) : null;
            data.Add(new { targetId = id, state = url is null ? "Error" : "Completed", imageUrl = url, version = "TN3" });
        }
        return new { data };
    }

    
    
    [HttpGet("/_h/thumbnails/v1/assets")]
    public async Task<object> Assets([FromQuery] string? assetIds, [FromQuery] string? size)
    {
        var ids = Ids(assetIds);
        var covers = await GroupImageStore.CoverThumbnailsAsync(db, ids);
        var items = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var data = new List<object>();
        foreach (var id in ids)
        {
            var it = items.GetValueOrDefault(id);
            var url = covers.GetValueOrDefault(id) ?? (it is null ? null : await render.Item2dUrl(it, AvatarRender.Size(size)));
            data.Add(new { targetId = id, state = url is not null ? "Completed" : it?.SourceAssetId is null || it.AssetTypeId == ProfileBackgrounds.AssetType ? "Pending" : "Error", imageUrl = url, version = url is null ? null : "TN3" });
        }
        return new { data };
    }

    
    
    [HttpGet("/_h/thumbnails/v1/asset-thumbnail-animated")]
    public async Task<object> Animated([FromQuery] long assetId)
    {
        var it = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == assetId);
        string? url = null;
        if (it?.ItemType == ItemType.Bundle)
        {
            var parts = (await BundlesController.ContentsAsync(db, [assetId]))[assetId];
            var anim = parts.FirstOrDefault(p => p.AssetTypeId == 51) ?? parts.FirstOrDefault(p => p.AssetTypeId is >= 48 and <= 55);
            if (anim?.SourceAssetId is not null) url = await render.Animated3dUrl(new UserAvatar { AvatarType = "R15" }, parts, anim.SourceAssetId);
        }
        else if (it?.SourceAssetId is not null && it.AssetTypeId is >= 48 and <= 55)
            url = await render.Animated3dUrl(new UserAvatar { AvatarType = "R15" }, [], it.SourceAssetId);
        return new { targetId = assetId, state = url is null ? "Error" : "Completed", imageUrl = url, version = "TN3" };
    }

    
    [HttpGet("/_h/thumbnails/v1/users/outfit-3d")]
    public async Task<object> Outfit3d([FromQuery] long outfitId)
    {
        var o = await db.UserOutfits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == outfitId);
        var url = o is null ? null : await render.Outfit3dUrl(db, o);
        return new { targetId = outfitId, state = url is null ? "Error" : "Completed", imageUrl = url, version = "TN3" };
    }

    [HttpGet("/_h/thumbnails/v1/assets-thumbnail-3d")]
    public async Task<object> Asset3d([FromQuery] long assetId)
    {
        var it = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == assetId);
        var url = it is null ? null : await render.Item3dUrl(it);
        return new { targetId = assetId, state = url is null ? "Error" : "Completed", imageUrl = url, version = "TN3" };
    }

    
    [HttpGet("/thumbs/3d/{hash}")]
    public async Task<IActionResult> File(string hash)
    {
        if (!Hash().IsMatch(hash)) return NotFound();
        var f = await render.File(hash);
        if (f is null) return NotFound();
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return File(f.Value.Body, f.Value.Type);
    }

    [GeneratedRegex("^[0-9a-f]{32}$")] private static partial Regex Hash();

    static List<long> Ids(string? s) => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
        .Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
}
