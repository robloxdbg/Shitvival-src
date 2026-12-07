using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;



[ApiController]
public class ProductInfoController(AppDb db) : ControllerBase
{
    [HttpGet("/_h/economy/v2/assets/{id:long}/details")]
    public async Task<IActionResult> Details(long id)
    {
        var place = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.RootPlaceId == id);
        if (place is not null)
            return Ok(Info(id, place.Name, place.Description, 9, place.CreatorTargetId, place.CreatorType.ToString(),
                await CreatorName(place.CreatorType, place.CreatorTargetId), place.CreatedAt, false, null));
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id);
        if (item is null) return NotFound(new { errors = new[] { new { code = 20, message = "The asset id is invalid." } } });
        return Ok(Info(id, item.Name, item.Description, item.AssetTypeId, item.CreatorTargetId, item.CreatorType.ToString(),
            await CreatorName(item.CreatorType, item.CreatorTargetId), item.CreatedAt, item.IsForSale, item.PriceRobux));
    }

    async Task<string> CreatorName(CreatorType type, long id) => (type == CreatorType.User
        ? await db.Users.Where(u => u.Id == id).Select(u => u.Username).FirstOrDefaultAsync()
        : await db.Groups.Where(g => g.Id == id).Select(g => g.Name).FirstOrDefaultAsync()) ?? "";

    
    static Dictionary<string, object?> Info(long id, string name, string? description, int assetType, long creatorId, string creatorType,
        string creatorName, DateTime created, bool forSale, long? price) => new()
    {
        ["TargetId"] = id, ["ProductType"] = "User Product", ["AssetId"] = id, ["ProductId"] = id, ["Name"] = name,
        ["Description"] = description ?? "", ["AssetTypeId"] = assetType,
        ["Creator"] = new Dictionary<string, object> { ["Id"] = creatorId, ["Name"] = creatorName, ["CreatorType"] = creatorType, ["CreatorTargetId"] = creatorId },
        ["IconImageAssetId"] = 0, ["Created"] = created, ["Updated"] = created, ["PriceInRobux"] = forSale ? price : null,
        ["Sales"] = 0, ["IsNew"] = false, ["IsForSale"] = forSale, ["IsPublicDomain"] = false, ["IsLimited"] = false,
        ["IsLimitedUnique"] = false, ["Remaining"] = null, ["MinimumMembershipLevel"] = 0,
    };
}
