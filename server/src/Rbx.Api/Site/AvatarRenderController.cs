using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;








[ApiController]
public class AvatarRenderController(AppDb db, AvatarRender render) : ControllerBase
{
    [HttpPost("/_h/avatar/v1/avatar/render")]
    public async Task<IActionResult> Render()
    {
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var root = doc.RootElement;
        if (!root.TryGetProperty("avatarDefinition", out var def)) return BadRequest();
        var thumb = root.TryGetProperty("thumbnailConfig", out var t) ? t : default;
        var type = thumb.ValueKind == JsonValueKind.Object && thumb.TryGetProperty("thumbnailType", out var tt) ? tt.GetString() ?? "3d" : "3d";
        var size = thumb.ValueKind == JsonValueKind.Object && thumb.TryGetProperty("size", out var sz) ? AvatarRender.Size(sz.ValueKind == JsonValueKind.String ? sz.GetString() : sz.ToString()) : 420;

        var ids = new List<long>();
        if (def.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            ids.AddRange(assets.EnumerateArray().Select(a => a.TryGetProperty("id", out var id) ? JsonIds.Id(id) : null).Where(x => x is not null).Select(x => x!.Value).Distinct());
        var items = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && i.SourceAssetId != null).ToListAsync();
        var byId = items.ToDictionary(i => i.Id);

        var avatarType = def.TryGetProperty("playerAvatarType", out var pat) && pat.TryGetProperty("playerAvatarType", out var patv) ? patv.GetString() : "R6";
        var scales = def.TryGetProperty("scales", out var sc) ? sc : default;
        var colors = def.TryGetProperty("bodyColors", out var bc) ? bc : default;

        
        var bodyColor3s = new Dictionary<string, string?>();
        foreach (var part in new[] { "head", "torso", "leftArm", "rightArm", "leftLeg", "rightLeg" })
        {
            var key = part + "Color";
            if (colors.ValueKind == JsonValueKind.Object && colors.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                bodyColor3s[part + "Color3"] = "#" + v.GetString();
        }

        var description = new Dictionary<string, object?>
        {
            ["playerAvatarType"] = avatarType,
            ["scales"] = scales.ValueKind == JsonValueKind.Object ? JsonSerializer.Deserialize<object>(scales.GetRawText()) : null,
            ["bodyColor3s"] = bodyColor3s,
            ["assets"] = ids.Where(byId.ContainsKey).Select(id => new { id = byId[id].SourceAssetId, assetType = new { id = byId[id].AssetTypeId } }).ToList(),
        };

        var hash = type == "3d" ? await render.Avatar3dFromDescription(description) : await render.Avatar2dFromDescription(description, size);
        if (hash is null) return StatusCode(StatusCodes.Status500InternalServerError, new { errors = new[] { new { code = 0, message = "The avatar could not be rendered." } } });
        return new JsonResult(new { targetId = 0, state = "Completed", imageUrl = "https://ryzon.wtf/thumbs/3d/" + hash, version = "TN3" });
    }
}
