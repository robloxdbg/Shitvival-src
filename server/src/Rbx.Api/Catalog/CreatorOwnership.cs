using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Catalog;





public static class CreatorOwnership
{
    public static async Task GrantCreatorCopiesAsync(AppDb db, IEnumerable<CatalogItem> items)
    {
        var granted = false;
        foreach (var item in items)
        {
            if (item.CreatorType != CreatorType.User || item.Id == 0) continue;
            if (!await db.Users.AnyAsync(u => u.Id == item.CreatorTargetId)) continue;
            if (await db.UserAssets.AnyAsync(a => a.UserId == item.CreatorTargetId && a.CatalogItemId == item.Id)) continue;
            db.UserAssets.Add(new UserAsset
            {
                UserId = item.CreatorTargetId, CatalogItemId = item.Id, Acquisition = AcquisitionKind.CreatorCopy, PricePaid = 0,
                Collectible = item.Limited != LimitedKind.None || item.TotalQuantity is not null,
            });
            granted = true;
        }
        if (granted) await db.SaveChangesAsync();
    }
}
