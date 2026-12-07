using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rbx.Api.Catalog;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Notifications;
using Rbx.Api.Premium;

namespace Rbx.Api.Controllers;

public record PurchaseRequest([Required] long? ExpectedPrice, long? ExpectedCreatorTargetId = null, long? ExpectedSellerId = null, long? UserAssetId = null, long? CollectibleItemInstanceId = null); 
public record InventoryPrivacyRequest([Required] string InventoryPrivacy);


public class EconomyOptions
{
    
    public decimal CreatorShare { get; set; } = 0.7m;
}

[ApiController]
public class InventoryController(AppDb db, NotificationService notes, PremiumService premium, Microsoft.Extensions.Options.IOptions<EconomyOptions> econ) : ControllerBase
{
    
    
    
    
    [HttpPost("/v1/purchases/products/{itemId:long}")]
    [HttpPost("/_h/economy/v1/purchases/products/{itemId:long}")]
    public async Task<object> Purchase(long itemId, PurchaseRequest req)
    {
        var me = HttpContext.RequireUser();
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId) ?? throw ApiException.NotFound("Item not found.");
        await Privacy.EnsureCanSpend(db, me.Id);
        if ((req.UserAssetId ?? req.CollectibleItemInstanceId) is { } resaleCopy) return await ResaleController.Purchase(db, me, itemId, resaleCopy,
            req.ExpectedPrice ?? throw ApiException.BadRequest(2, "The price of this item has changed."), req.ExpectedSellerId);
        var now = DateTime.UtcNow;
        if (!CatalogController.OnSaleNow(item, now)) throw ApiException.BadRequest(1, "This item is not currently for sale.");
        var price = item.PriceRobux!.Value;
        var member = await premium.IsActiveAsync(me.Id, now);
        var account = await db.EconomyAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == me.Id);
        var percent = member && Site.EconomyController.Booster(account, now) ? 10 : 0;
        var payable = (long)Math.Floor(price * (100 - percent) / 100.0);
        if (req.ExpectedPrice != price && req.ExpectedPrice != payable) throw ApiException.BadRequest(2, "The price of this item has changed.");
        if ((req.ExpectedCreatorTargetId ?? req.ExpectedSellerId) is { } seller && seller != item.CreatorTargetId) throw ApiException.BadRequest(3, "The seller of this item has changed.");
        if (item.PremiumOnly && !member) throw ApiException.Forbidden(4, "This item requires a Premium membership.");
        
        
        var collectible = item.Limited != LimitedKind.None || item.TotalQuantity is not null;
        if (await db.UserAssets.AnyAsync(a => a.UserId == me.Id && a.CatalogItemId == itemId)) throw ApiException.Conflict(5, "You already own this item.");
        
        var selfPurchase = item.CreatorType == CreatorType.User && item.CreatorTargetId == me.Id;
        var charge = selfPurchase ? 0 : payable;

        await using var t = await db.Database.BeginTransactionAsync();
        try
        {
            if (charge > 0)
            {
                var debited = await db.Users.Where(u => u.Id == me.Id && u.Robux >= charge).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux - charge));
                if (debited == 0) throw ApiException.BadRequest(6, "You do not have enough Robux to purchase this item.");
            }
            int? serial = null;
            if (item.TotalQuantity is not null && !selfPurchase)
            {
                
                
                var left = await db.Database.SqlQuery<int>($@"UPDATE catalog_items SET ""RemainingQuantity"" = ""RemainingQuantity"" - 1
                    WHERE ""Id"" = {itemId} AND ""RemainingQuantity"" > 0 RETURNING ""RemainingQuantity"" AS ""Value""").ToListAsync();
                if (left.Count == 0) throw ApiException.BadRequest(7, "This item is sold out.");
                serial = (await db.UserAssets.Where(a => a.CatalogItemId == itemId && a.SerialNumber != null).MaxAsync(a => (int?)a.SerialNumber) ?? 0) + 1;
                if (serial > item.TotalQuantity.Value) throw ApiException.BadRequest(7, "This item is sold out.");
            }
            Transaction? buyerTx = null;
            if (charge > 0)
            {
                buyerTx = new Transaction { UserId = me.Id, Kind = TransactionKind.Purchase, Description = item.Name, Amount = -charge,
                    CounterpartyUserId = item.CreatorType == CreatorType.User ? item.CreatorTargetId : null,
                    CounterpartyGroupId = item.CreatorType == CreatorType.Group ? item.CreatorTargetId : null };
                db.Transactions.Add(buyerTx);
                await db.SaveChangesAsync();
            }
            var ua = new UserAsset { UserId = me.Id, CatalogItemId = itemId, Acquisition = selfPurchase ? AcquisitionKind.CreatorCopy : AcquisitionKind.Purchase, SerialNumber = serial, PurchaseTransactionId = buyerTx?.Id, PricePaid = charge,
                Collectible = collectible };
            db.UserAssets.Add(ua);
            if (item.ItemType == ItemType.Bundle)
            {   
                var parts = await db.BundleItems.Where(b => b.BundleId == itemId).Select(b => b.CatalogItemId).ToListAsync();
                var have = await db.UserAssets.Where(a => a.UserId == me.Id && parts.Contains(a.CatalogItemId)).Select(a => a.CatalogItemId).ToListAsync();
                foreach (var p in parts.Except(have)) db.UserAssets.Add(new UserAsset { UserId = me.Id, CatalogItemId = p, Acquisition = AcquisitionKind.Purchase, PurchaseTransactionId = buyerTx?.Id, PricePaid = 0 });
            }

            
            
            var payout = selfPurchase ? 0 : (long)Math.Floor(charge * econ.Value.CreatorShare);
            if (payout > 0 && item.CreatorType == CreatorType.User && await db.Users.AnyAsync(u => u.Id == item.CreatorTargetId))
            {
                await db.Users.Where(u => u.Id == item.CreatorTargetId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + payout));
                db.Transactions.Add(new Transaction { UserId = item.CreatorTargetId, Kind = TransactionKind.Sale, Description = item.Name, Amount = payout, CounterpartyUserId = me.Id });
            }
            else if (payout > 0 && item.CreatorType == CreatorType.Group)
                await db.Groups.Where(g => g.Id == item.CreatorTargetId).ExecuteUpdateAsync(s => s.SetProperty(g => g.Funds, g => g.Funds + payout));
            var notify = selfPurchase ? 0 : item.CreatorType == CreatorType.User ? item.CreatorTargetId
                : await db.Groups.Where(g => g.Id == item.CreatorTargetId).Select(g => g.OwnerId).FirstOrDefaultAsync();
            if (notify != 0 && await db.Users.AnyAsync(u => u.Id == notify))
                notes.Add(notify, NotificationCategory.ItemSold, me.Id, catalogItemId: itemId, amount: payout);

            await db.SaveChangesAsync();
            await t.CommitAsync();
            return new { purchased = true, reason = "Success", productId = itemId, price = charge, userAssetId = ua.Id, serialNumber = serial };
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_user_assets_UserId_CatalogItemId" })
        {
            
            throw ApiException.Conflict(5, "You already own this item.");
        }
    }

    
    [HttpPost("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/purchase-item")]
    [HttpPost("/_h/apis/marketplace-sales/v1/item/{collectibleItemId}/purchase-resale")]
    [HttpPost("/_h/marketplace-sales/v1/item/{collectibleItemId}/purchase-item")]
    [HttpPost("/_h/marketplace-sales/v1/item/{collectibleItemId}/purchase-resale")]
    public Task<object> PurchaseCollectible(string collectibleItemId, PurchaseRequest req)
    {
        var itemId = Catalog.Collectibles.ItemIdFor(collectibleItemId) ?? throw ApiException.NotFound("Item not found.");
        return Purchase(itemId, req);
    }

    // The 2026 shopping cart posts every line item here (cloud/v2/avatar-marketplace-orders) and reads a per-line status back.
    [HttpPost("/_h/apis/cloud/v2/avatar-marketplace-orders")]
    [HttpPost("/_h/cloud/v2/avatar-marketplace-orders")]
    public async Task<object> MarketplaceOrder([FromBody] System.Text.Json.JsonElement body)
    {
        HttpContext.RequireUser();
        var results = new List<object>();
        if (body.TryGetProperty("fulfillmentGroups", out var groups) && groups.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var g in groups.EnumerateArray())
            {
                var lines = new List<object>();
                if (g.TryGetProperty("lineItems", out var items))
                    foreach (var li in items.EnumerateArray())
                    {
                        string? S(string k) => li.TryGetProperty(k, out var v) ? (v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : v.ToString()) : null;
                        var idText = S("virtualEconomyProductId") ?? S("collectibleProductId");
                        long? price = li.TryGetProperty("agreedPriceRobux", out var pv) && pv.TryGetInt64(out var pl) ? pl : null;
                        try
                        {
                            var itemId = long.TryParse(idText, out var parsed) ? parsed : Catalog.Collectibles.ItemIdFor(idText) ?? throw ApiException.NotFound("Item not found.");
                            long? copy = long.TryParse(S("limitedV1InstanceId"), out var c) ? c : null;
                            await Purchase(itemId, new PurchaseRequest(price, UserAssetId: copy));
                            lines.Add(new { status = "SUCCEEDED" });
                        }
                        catch (ApiException e)
                        {
                            db.ChangeTracker.Clear();
                            var reason = (e.Status, e.Code) switch { (409, _) => "ALREADY_OWNED", (400, 6) => "INSUFFICIENT_ROBUX", (403, 4) => "INSUFFICIENT_MEMBERSHIP", (400, 1) or (400, 7) or (404, _) => "NOT_FOR_SALE", _ => "INTERNAL" };
                            lines.Add(new { status = "FAILED", errorReason = reason });
                        }
                    }
                results.Add(new { lineItems = lines });
            }
        return new { fulfillmentGroups = results };
    }

    [HttpGet("/v2/users/{userId:long}/inventory")]
    public async Task<object> Inventory(long userId, [FromQuery] string? assetTypes, [FromQuery] int limit = 10, [FromQuery] string? cursor = null, [FromQuery] string sortOrder = "Desc")
    {
        await EnsureCanView(userId);
        if (limit is not (10 or 25 or 50 or 100)) throw ApiException.BadRequest(4, "Invalid limit. Allowed: 10, 25, 50, 100.");
        if (sortOrder is not ("Asc" or "Desc")) throw ApiException.BadRequest(5, "Invalid sort order.");
        var q = db.UserAssets.AsNoTracking().Where(a => a.UserId == userId);
        if (!string.IsNullOrWhiteSpace(assetTypes))
        {
            var ids = new List<int>();
            foreach (var p in assetTypes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                ids.Add(int.TryParse(p, out var v) && Taxonomy.IsKnownAssetType(v) ? v : throw ApiException.BadRequest(3, $"Invalid asset type: {p}."));
            q = q.Where(a => ids.Contains(a.Item.AssetTypeId));
        }
        q = sortOrder == "Asc" ? q.OrderBy(a => a.Id) : q.OrderByDescending(a => a.Id);
        var offset = Cursor.Decode(cursor);
        var rows = await q.Skip(offset).Take(limit + 1).Select(a => new
        {
            userAssetId = a.Id, assetId = a.CatalogItemId, assetName = a.Item.Name, assetType = a.Item.AssetTypeId,
            serialNumber = a.SerialNumber, created = a.AcquiredAt,
        }).ToListAsync();
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit).Select(r => new { r.userAssetId, r.assetId, r.assetName, assetType = r.assetType, assetTypeName = Taxonomy.AssetTypes.GetValueOrDefault(r.assetType), r.serialNumber, r.created }),
        };
    }

    
    
    [HttpGet("/v1/users/{userId:long}/assets/collectibles")]
    [HttpGet("/_h/inventory/v1/users/{userId:long}/assets/collectibles")]
    public async Task<object> CollectibleCopies(long userId, [FromQuery] int? assetType = null, [FromQuery] int limit = 100, [FromQuery] string? cursor = null, [FromQuery] string sortOrder = "Desc")
    {
        await EnsureCanView(userId);
        if (limit is not (10 or 25 or 50 or 100)) throw ApiException.BadRequest(4, "Invalid limit. Allowed: 10, 25, 50, 100.");
        var q = db.UserAssets.AsNoTracking().Where(a => a.UserId == userId && a.Collectible);
        if (assetType is { } t) q = q.Where(a => a.Item.AssetTypeId == t);
        q = sortOrder == "Asc" ? q.OrderBy(a => a.Id) : q.OrderByDescending(a => a.Id);
        var offset = Cursor.Decode(cursor);
        var rows = await q.Skip(offset).Take(limit + 1).Select(a => new
        {
            userAssetId = a.Id, serialNumber = a.SerialNumber, assetId = a.CatalogItemId, name = a.Item.Name,
            recentAveragePrice = a.Item.RecentAveragePrice, originalPrice = a.Item.PriceRobux, assetStock = a.Item.TotalQuantity,
        }).ToListAsync();
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit).Select(r => new
            {
                r.userAssetId, r.serialNumber, r.assetId, r.name, r.recentAveragePrice, r.originalPrice, r.assetStock,
                buildersClubMembershipType = 0, isOnHold = false,
            }),
        };
    }

    
    [HttpGet("/v1/users/{userId:long}/items/{itemType}/{itemId:long}/is-owned")]
    public async Task<bool> IsOwned(long userId, string itemType, long itemId)
    {
        if (!Enum.TryParse<ItemType>(itemType, true, out _)) throw ApiException.BadRequest(1, "Invalid item type.");
        await EnsureCanView(userId);
        return await db.UserAssets.AnyAsync(a => a.UserId == userId && a.CatalogItemId == itemId);
    }

    
    [HttpGet("/v1/users/{userId:long}/categories")]
    public async Task<object> Categories(long userId)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId)) throw ApiException.NotFound("The user id is invalid.");
        return new
        {
            categories = Taxonomy.CategoryNames.OrderBy(c => c.Value).Select(c => new
            {
                name = c.Value, displayName = c.Value, categoryType = c.Value,
                items = Taxonomy.AssetTypesInCategory(c.Key).OrderBy(a => a).Select(a => new { name = Taxonomy.AssetTypes[a], displayName = Taxonomy.AssetTypes[a], filter = (string?)null, id = a, type = "AssetType", categoryType = Taxonomy.AssetTypes[a] }),
            }),
        };
    }

    
    [HttpGet("/v2/assets/{itemId:long}/owners")]
    public async Task<object> Owners(long itemId, [FromQuery] int limit = 10, [FromQuery] string? cursor = null)
    {
        var me = HttpContext.RequireUser();
        var item = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId) ?? throw ApiException.NotFound("Item not found.");
        if (!await CatalogController.CanManage(db, me.Id, item)) throw ApiException.Forbidden(2, "You do not have permission to view the owners of this asset.");
        if (limit is not (10 or 25 or 50 or 100)) throw ApiException.BadRequest(4, "Invalid limit.");
        var offset = Cursor.Decode(cursor);
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == itemId).OrderBy(a => a.Id).Skip(offset).Take(limit + 1)
            .Join(db.Users, a => a.UserId, u => u.Id, (a, u) => new { id = a.Id, serialNumber = a.SerialNumber, owner = new { id = u.Id, type = "User", name = u.Username }, created = a.AcquiredAt })
            .ToListAsync();
        return new
        {
            previousPageCursor = offset > 0 ? Cursor.Encode(Math.Max(0, offset - limit)) : null,
            nextPageCursor = rows.Count > limit ? Cursor.Encode(offset + limit) : null,
            data = rows.Take(limit),
        };
    }

    [HttpPost("/v1/inventory-privacy")]
    public async Task<object> SetPrivacy(InventoryPrivacyRequest req)
    {
        var me = HttpContext.RequireUser();
        var isPublic = req.InventoryPrivacy switch { "AllUsers" => true, "NoOne" => false, _ => throw ApiException.BadRequest(1, "Invalid inventory privacy.") };
        var user = await db.Users.SingleAsync(u => u.Id == me.Id);
        user.InventoryPublic = isPublic;
        
        var settings = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(user.Settings) ? "{}" : user.Settings)!.AsObject();
        settings["whoCanSeeMyInventory"] = req.InventoryPrivacy;
        user.Settings = settings.ToJsonString();
        await db.SaveChangesAsync();
        return new { inventoryPrivacy = req.InventoryPrivacy };
    }

    async Task EnsureCanView(long userId)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId) ?? throw ApiException.NotFound("The user id is invalid.");
        if (!await Privacy.SeesInventory(db, HttpContext.CurrentUserOrNull()?.Id, u)) throw ApiException.Forbidden(1, "You don't have permissions to view the specified user's inventory.");
    }
}
