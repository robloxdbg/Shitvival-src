using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Catalog;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;






[ApiController]
public class MarketplaceSalesController(AppDb db) : ControllerBase
{
    // Cart pricing: the amount the viewer would pay per collectible id (Plus discount included).
    [HttpPost("/_h/apis/marketplace-sales/v1/cart-pricing")]
    [HttpPost("/_h/marketplace-sales/v1/cart-pricing")]
    public async Task<IActionResult> CartPricing([FromBody] System.Text.Json.JsonElement body)
    {
        var me = HttpContext.CurrentUserOrNull();
        var wanted = new List<(string Id, long ItemId)>();
        if (body.TryGetProperty("items", out var arr) && arr.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var e in arr.EnumerateArray())
                if (e.TryGetProperty("collectibleItemId", out var c) && c.GetString() is { } cid && Collectibles.ItemIdFor(cid) is { } iid) wanted.Add((cid, iid));
        var ids = wanted.Select(w => w.ItemId).Distinct().ToList();
        var items = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id);
        var percent = 0;
        if (me != null)
        {
            var now = DateTime.UtcNow;
            var account = await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == me.Id);
            if (Site.EconomyController.Booster(account, now) && await HttpContext.RequestServices.GetRequiredService<Premium.PremiumService>().IsActiveAsync(me.Id, now)) percent = 10;
        }
        return new JsonResult(new
        {
            items = wanted.Where(w => items.ContainsKey(w.ItemId)).Select(w =>
            {
                var price = items[w.ItemId].PriceRobux ?? 0;
                return new { collectibleItemId = w.Id, priceInRobux = (long)Math.Floor(price * (100 - percent) / 100.0) };
            }),
        });
    }

    // Cart and item page read product data for collectible ids here.
    [HttpPost("/_h/apis/marketplace-items/v1/items/details")]
    [HttpPost("/_h/marketplace-items/v1/items/details")]
    public async Task<IActionResult> ItemDetails([FromBody] System.Text.Json.JsonElement body)
    {
        var ids = new List<long>();
        if (body.TryGetProperty("itemIds", out var arr) && arr.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var e in arr.EnumerateArray()) if (Collectibles.ItemIdFor(e.GetString()) is { } id) ids.Add(id);
        var items = await db.CatalogItems.AsNoTracking().Where(i => ids.Contains(i.Id) && i.TakenDownAt == null).ToListAsync();
        var names = await CatalogController.CreatorNames(db, items);
        var now = DateTime.UtcNow;
        var lowest = await db.UserAssets.Where(a => ids.Contains(a.CatalogItemId) && a.ResalePrice != null).GroupBy(a => a.CatalogItemId)
            .Select(g => new { g.Key, Min = g.Min(a => a.ResalePrice) }).ToDictionaryAsync(x => x.Key, x => x.Min);
        return new JsonResult(items.Select(i =>
        {
            var onSale = CatalogController.OnSaleNow(i, now);
            return new
            {
                collectibleItemId = Collectibles.IdFor(i.Id), name = i.Name, description = i.Description, collectibleProductId = Collectibles.IdFor(i.Id),
                itemType = 1, itemRestrictions = (object?)null, creatorHasVerifiedBadge = false, creatorType = i.CreatorType.ToString(),
                itemTargetId = i.Id, itemTargetType = 1, creatorId = i.CreatorTargetId, creatorName = names.GetValueOrDefault((i.CreatorType, i.CreatorTargetId), ""),
                price = onSale ? i.PriceRobux : null, lowestPrice = onSale ? i.PriceRobux : lowest.GetValueOrDefault(i.Id), hasResellers = lowest.ContainsKey(i.Id),
                unitsAvailableForConsumption = i.RemainingQuantity ?? 0, offSaleDeadline = "0001-01-01T00:00:00", assetStock = i.TotalQuantity ?? 0, errorCode = (string?)null,
                saleLocationType = "ShopAndAllExperiences", universeIds = Array.Empty<long>(), experiences = (object?)null, sales = 0, lowestResalePrice = lowest.GetValueOrDefault(i.Id) ?? 0,
            };
        }).ToList());
    }

    static object Instance(CatalogItem item, UserAsset a) => new
    {
        collectibleItemId = Collectibles.IdFor(item.Id),
        collectibleInstanceId = a.Id.ToString(),
        collectibleItemInstanceId = a.Id.ToString(),
        collectibleProductId = item.Id.ToString(),
        serialNumber = a.SerialNumber,
        price = a.ResalePrice,
        saleState = a.ResalePrice is null ? "OffSale" : "OnSale",
        isHeld = false,
        originalPrice = item.PriceRobux,
    };

    
    [HttpGet("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resellable-instances")]
    [HttpGet("/_h/marketplace-sales/v1/item/{collectibleItemId}/resellable-instances")]
    [HttpGet("/marketplace-sales/v1/item/{collectibleItemId}/resellable-instances")]
    public async Task<IActionResult> OwnedInstances(string collectibleItemId, [FromQuery] string ownerType = "User", [FromQuery] long? ownerId = null, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        var itemId = Collectibles.ItemIdFor(collectibleItemId);
        var item = itemId is { } id ? await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) : null;
        if (item is null) return NotFound(new { errors = new[] { new { code = 3, message = "Item not found." } } });
        var owner = ownerId ?? HttpContext.CurrentUserOrNull()?.Id;
        if (owner is null || ownerType != "User") return Ok(new { itemInstances = Array.Empty<object>(), nextPageCursor = (string?)null, previousPageCursor = (string?)null });
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        limit = limit is > 0 and <= 100 ? limit : 10;
        var copies = await db.UserAssets.AsNoTracking().Where(a => a.UserId == owner && a.CatalogItemId == item.Id)
            .OrderBy(a => a.SerialNumber ?? 0).ThenBy(a => a.Id).Skip(skip).Take(limit + 1).ToListAsync();
        var more = copies.Count > limit;
        return Ok(new
        {
            
            itemInstances = copies.Take(limit).Select(a => Instance(item, a)).ToArray(),
            nextPageCursor = more ? (skip + limit).ToString() : null,
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null,
        });
    }

    
    [HttpGet("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resale-data")]
    [HttpGet("/_h/marketplace-sales/v1/item/{collectibleItemId}/resale-data")]
    [HttpGet("/marketplace-sales/v1/item/{collectibleItemId}/resale-data")]
    public async Task<IActionResult> ResaleData(string collectibleItemId)
    {
        var itemId = Collectibles.ItemIdFor(collectibleItemId);
        var item = itemId is { } id ? await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) : null;
        if (item is null) return NotFound(new { errors = new[] { new { code = 3, message = "Item not found." } } });
        var since = DateTime.UtcNow.Date.AddDays(-180);
        var sales = await db.ResaleSales.AsNoTracking().Where(s => s.CatalogItemId == item.Id && s.CreatedAt >= since)
            .OrderBy(s => s.CreatedAt).Select(s => new { s.Price, s.CreatedAt }).ToListAsync();
        var cheapest = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == item.Id && a.ResalePrice != null)
            .OrderBy(a => a.ResalePrice).Select(a => new { a.Id, a.ResalePrice }).FirstOrDefaultAsync();
        return Ok(new
        {
            collectibleItemId = Collectibles.IdFor(item.Id),
            collectibleProductId = item.Id,
            originalPrice = item.PriceRobux,
            sales = sales.Count,
            recentAveragePrice = item.RecentAveragePrice,
            priceDataPoints = sales.Select(s => new { date = s.CreatedAt, value = s.Price }).ToArray(),
            volumeDataPoints = sales.GroupBy(s => s.CreatedAt.Date).Select(g => new { date = g.Key, value = g.Count() }).ToArray(),
            lowestResalePrice = cheapest?.ResalePrice ?? 0,
            lowestAvailableResaleItemInstanceId = cheapest?.Id.ToString(),
            lowestAvailableResaleProductId = cheapest is null ? null : item.Id.ToString(),
            hasResellers = cheapest is not null,
        });
    }

    
    [HttpGet("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resellable-copies")]
    [HttpGet("/_h/marketplace-sales/v1/item/{collectibleItemId}/resellable-copies")]
    [HttpGet("/marketplace-sales/v1/item/{collectibleItemId}/resellable-copies")]
    public async Task<IActionResult> ResellableCopies(string collectibleItemId, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        var itemId = Collectibles.ItemIdFor(collectibleItemId);
        var item = itemId is { } id ? await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) : null;
        if (item is null) return NotFound(new { errors = new[] { new { code = 3, message = "Item not found." } } });
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        limit = limit is > 0 and <= 100 ? limit : 10;
        var copies = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == item.Id && a.ResalePrice != null)
            .OrderBy(a => a.ResalePrice).ThenBy(a => a.Id).Skip(skip).Take(limit + 1).ToListAsync();
        var sellers = await db.Users.AsNoTracking().Where(u => copies.Select(x => x.UserId).Contains(u.Id))
            .Select(u => new { u.Id, u.Username, u.DisplayName }).ToDictionaryAsync(u => u.Id);
        var more = copies.Count > limit;
        return Ok(new
        {
            data = copies.Take(limit).Select(a => new
            {
                collectibleItemId = Collectibles.IdFor(item.Id),
                collectibleInstanceId = a.Id.ToString(),
                collectibleProductId = item.Id.ToString(),
                serialNumber = a.SerialNumber,
                price = a.ResalePrice,
                saleState = "OnSale",
                seller = sellers.TryGetValue(a.UserId, out var s) ? new { id = s.Id, name = s.Username, displayName = s.DisplayName } : null,
            }).ToArray(),
            nextPageCursor = more ? (skip + limit).ToString() : null,
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null,
        });
    }

    
    [HttpGet("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resellers")]
    [HttpGet("/_h/marketplace-sales/v1/item/{collectibleItemId}/resellers")]
    public async Task<IActionResult> Resellers(string collectibleItemId, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        var itemId = Collectibles.ItemIdFor(collectibleItemId);
        var item = itemId is { } id ? await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) : null;
        if (item is null) return NotFound(new { errors = new[] { new { code = 3, message = "Item not found." } } });
        limit = limit is > 0 and <= 100 ? limit : 10;
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == item.Id && a.ResalePrice != null)
            .OrderBy(a => a.ResalePrice).ThenBy(a => a.Id).Skip(skip).Take(limit + 1).ToListAsync();
        var sellers = await db.Users.AsNoTracking().Where(u => rows.Select(r => r.UserId).Contains(u.Id))
            .Select(u => new { u.Id, u.Username, u.HasVerifiedBadge }).ToDictionaryAsync(u => u.Id);
        return Ok(new
        {
            data = rows.Take(limit).Select(a => new
            {
                userAssetId = a.Id, price = a.ResalePrice, serialNumber = a.SerialNumber,
                seller = sellers.TryGetValue(a.UserId, out var s) ? new { id = s.Id, type = "User", name = s.Username, hasVerifiedBadge = s.HasVerifiedBadge } : null,
            }).ToArray(),
            nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null,
        });
    }
}
