using Microsoft.EntityFrameworkCore;
using Rbx.Api.Controllers;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

public static class PurchasedBundleOutfits
{
    public static async Task<UserOutfit?> EnsureAsync(AppDb db, CatalogItem bundle, List<CatalogItem> parts)
    {
        if (parts.Count == 0) return null;
        var existing = await db.UserOutfits.FirstOrDefaultAsync(o => o.SourceBundleId == bundle.Id);
        if (existing is not null) return existing;
        long? owner = bundle.CreatorType == CreatorType.User ? bundle.CreatorTargetId
            : await db.Groups.Where(g => g.Id == bundle.CreatorTargetId).Select(g => (long?)g.OwnerId).FirstOrDefaultAsync();
        if (owner is null || !await db.Users.AnyAsync(u => u.Id == owner)) return null;
        var known = BundleOutfits.Find(bundle.Name);
        var outfit = new UserOutfit {
            SourceBundleId = bundle.Id, UserId = owner.Value, Name = bundle.Name,
            AvatarType = known?.AvatarType ?? "R15", BodyColor3s = known?.BodyColor3s,
            CatalogItemIds = parts.Select(p => p.Id).Distinct().ToArray(),
            Height = known?.Height ?? 1, Width = known?.Width ?? 1, Head = known?.Head ?? 1, Depth = known?.Depth ?? 1,
            Proportion = known?.Proportion ?? 0, BodyType = known?.BodyType ?? 0
        };
        db.UserOutfits.Add(outfit);
        try { await db.SaveChangesAsync(); return outfit; }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505", ConstraintName: "IX_user_outfits_SourceBundleId" })
        {
            db.Entry(outfit).State = EntityState.Detached;
            return await db.UserOutfits.SingleAsync(o => o.SourceBundleId == bundle.Id);
        }
    }

    public static async Task GrantContentsAsync(AppDb db, long userId, List<long> parts, AcquisitionKind acquisition)
    {
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync() : null;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT \"Id\" FROM users WHERE \"Id\" = {userId} FOR UPDATE");
        var have = await db.UserAssets.Where(a => a.UserId == userId && parts.Contains(a.CatalogItemId)).Select(a => a.CatalogItemId).ToListAsync();
        foreach (var id in parts.Distinct().Except(have))
            db.UserAssets.Add(new UserAsset { UserId = userId, CatalogItemId = id, Acquisition = acquisition, PricePaid = 0 });
        await db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();
    }

    public static async Task<List<object>> InventoryRowsAsync(AppDb db, long userId)
    {
        var owned = await db.UserAssets.AsNoTracking().Include(a => a.Item)
            .Where(a => a.UserId == userId && a.Item.ItemType == ItemType.Bundle && a.Item.TakenDownAt == null
                && (a.Item.BundleType == null || a.Item.BundleType == 1 || a.Item.BundleType == 4 || a.Item.BundleType == 5))
            .OrderByDescending(a => a.AcquiredAt).ThenByDescending(a => a.Id).ToListAsync();
        var contents = await BundlesController.ContentsAsync(db, owned.Select(a => a.CatalogItemId));
        var result = new List<object>();
        foreach (var asset in owned.DistinctBy(a => a.CatalogItemId))
        {
            var parts = contents[asset.CatalogItemId];
            var outfit = await EnsureAsync(db, asset.Item, parts);
            if (outfit is null) continue;
            await GrantContentsAsync(db, userId, parts.Select(p => p.Id).ToList(), asset.Acquisition);
            result.Add(new {
                itemId = outfit.Id, bundleId = asset.CatalogItemId,
                itemCategory = new { itemType = 2, itemSubType = 1 }, itemName = asset.Item.Name,
                availabilityStatus = "Available", acquisitionTime = asset.AcquiredAt,
                outfitDetail = new {
                    playerAvatarType = outfit.AvatarType,
                    bodyColor3s = AvatarOutfitsController.Colors(outfit, "Color3"),
                    scales = new { height = outfit.Height, width = outfit.Width, head = outfit.Head, depth = outfit.Depth, proportion = outfit.Proportion, bodyType = outfit.BodyType },
                    assets = parts.Select(p => new { id = p.Id, assetType = new { id = p.AssetTypeId, name = AvatarController.TypeNames.GetValueOrDefault(p.AssetTypeId, "Unknown") } })
                }
            });
        }
        return result;
    }
}
