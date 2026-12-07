using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;







[ApiController]
public class TradesController(AppDb db) : ControllerBase
{
    public const int MaxItemsPerSide = 4;
    public const double RobuxFee = 0.3;
    static readonly TimeSpan Lifetime = TimeSpan.FromDays(5);

    

    [HttpGet("/_h/trades/v1/trades/metadata")]
    public object Metadata() => new { maxItemsPerSide = MaxItemsPerSide, minValueRatio = 0.5, tradeSystemMaxRobuxPercent = 0.5, tradeSystemRobuxFee = RobuxFee };

    [HttpGet("/_h/trades/v2/users/me/can-trade")]
    public object CanTradeMe()
    {
        var me = HttpContext.RequireUser();
        return new { userId = me.Id, canTrade = true, tradeEligibility = "Eligible", freeTradesAllowance = (object?)null,
            currencyTransferEligibility = new { canSend = true, canRequest = true } };
    }

    [HttpGet("/_h/trades/v1/users/{id:long}/can-trade-with")]
    public async Task<object> CanTradeWithV1(long id)
    {
        var me = HttpContext.RequireUser();
        if (id == me.Id) return new { canTrade = false, status = "CannotTradeWithSelf" };
        if (!await db.Users.AnyAsync(u => u.Id == id)) return new { canTrade = false, status = "UnknownError" };
        return await Privacy.TradesWith(db, me.Id, id) ? new { canTrade = true, status = "CanTrade" } : new { canTrade = false, status = "PrivacySettingsTooRestrictive" };
    }

    [HttpGet("/_h/trades/v2/users/{id:long}/can-trade-with")]
    public async Task<object> CanTradeWithV2(long id)
    {
        var me = HttpContext.RequireUser();
        var ok = await Privacy.TradesWith(db, me.Id, id);
        return new { userId = me.Id, targetUserId = id, canTrade = ok, mutualTradeEligibility = ok ? "Eligible" : id == me.Id ? "CannotTradeWithSelf" : "UnknownError",
            currencyTransferEligibility = new { canSend = ok, canRequest = ok } };
    }

    

    static TradeStatus[]? Statuses(string type) => type.ToLowerInvariant() switch
    {
        "inbound" or "outbound" => [TradeStatus.Open],
        "completed" => [TradeStatus.Completed],
        "inactive" => [TradeStatus.Declined, TradeStatus.Expired, TradeStatus.Countered, TradeStatus.RejectedDueToError],
        _ => null,
    };

    IQueryable<Trade> Of(long me, string type)
    {
        var st = Statuses(type) ?? throw ApiException.BadRequest(1, "Invalid trade status type.");
        var q = db.Trades.AsNoTracking().Where(t => st.Contains(t.Status));
        return type.ToLowerInvariant() switch
        {
            "inbound" => q.Where(t => t.RecipientId == me),
            "outbound" => q.Where(t => t.SenderId == me),
            _ => q.Where(t => t.SenderId == me || t.RecipientId == me),
        };
    }

    [HttpGet("/_h/trades/v1/trades/{type}/count")]
    public async Task<object> Count(string type)
    {
        var me = HttpContext.RequireUser();
        await ExpireOutdated(me.Id);
        return new { count = await Of(me.Id, type).CountAsync() };
    }

    [HttpGet("/_h/trades/v1/trades/{type:regex(^[[A-Za-z]]+$)}")]
    public async Task<object> List(string type, [FromQuery] int limit = 10, [FromQuery] string? cursor = null, [FromQuery] string? sortOrder = "Desc")
    {
        var me = HttpContext.RequireUser();
        if (type.Equals("metadata", StringComparison.OrdinalIgnoreCase)) return Metadata();
        await ExpireOutdated(me.Id);
        limit = limit is 10 or 25 or 50 or 100 ? limit : Math.Clamp(limit, 1, 100);
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        var q = Of(me.Id, type);
        q = sortOrder == "Asc" ? q.OrderBy(t => t.UpdatedAt).ThenBy(t => t.Id) : q.OrderByDescending(t => t.UpdatedAt).ThenByDescending(t => t.Id);
        var rows = await q.Skip(skip).Take(limit + 1).ToListAsync();
        var others = rows.Select(t => t.SenderId == me.Id ? t.RecipientId : t.SenderId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => others.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => new { id = u.Id, name = u.Username, displayName = u.DisplayName });
        return new
        {
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null,
            nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            data = rows.Take(limit).Select(t => new
            {
                id = t.Id, user = users.GetValueOrDefault(t.SenderId == me.Id ? t.RecipientId : t.SenderId),
                created = t.CreatedAt, expiration = t.ExpiresAt, isActive = t.Status == TradeStatus.Open, status = t.Status.ToString(),
            }),
        };
    }

    [HttpPost("/_h/trades/v1/trades/expire-outdated")]
    public async Task<object> ExpireOutdatedEndpoint() { var me = HttpContext.RequireUser(); await ExpireOutdated(me.Id); return new { }; }

    Task<int> ExpireOutdated(long me) => db.Trades
        .Where(t => (t.SenderId == me || t.RecipientId == me) && t.Status == TradeStatus.Open && t.ExpiresAt < DateTime.UtcNow)
        .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, TradeStatus.Expired).SetProperty(t => t.UpdatedAt, DateTime.UtcNow));

    

    async Task<Trade> Load(long id, long me)
    {
        var t = await db.Trades.Include(x => x.Items).ThenInclude(i => i.Asset).ThenInclude(a => a.Item).FirstOrDefaultAsync(x => x.Id == id);
        if (t is null || (t.SenderId != me && t.RecipientId != me)) throw ApiException.BadRequest(2, "The trade cannot be found or you are not authorized to view it.");
        if (t.Status == TradeStatus.Open && t.ExpiresAt < DateTime.UtcNow) { t.Status = TradeStatus.Expired; t.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync(); }
        return t;
    }

    static object Instance(UserAsset a) => new
    {
        collectibleItemInstanceId = a.Id.ToString(), itemTarget = new { itemType = "Asset", targetId = a.CatalogItemId.ToString() },
        itemName = a.Item.Name, serialNumber = a.SerialNumber, originalPrice = a.Item.PriceRobux, recentAveragePrice = a.Item.RecentAveragePrice,
        assetStock = a.Item.TotalQuantity, isOnHold = false,
    };

    [HttpGet("/_h/trades/v2/trades/{id:long}")]
    public async Task<object> DetailV2(long id)
    {
        var me = HttpContext.RequireUser();
        var t = await Load(id, me.Id);
        var users = await db.Users.AsNoTracking().Where(u => u.Id == t.SenderId || u.Id == t.RecipientId).ToDictionaryAsync(u => u.Id, u => new { id = u.Id, name = u.Username, displayName = u.DisplayName });
        object Offer(long uid, long robux, bool sender) => new { user = users.GetValueOrDefault(uid), robux, items = t.Items.Where(i => i.IsSenderSide == sender).Select(i => Instance(i.Asset)) };
        return new { tradeId = t.Id, status = t.Status.ToString(), participantAOffer = Offer(t.SenderId, t.SenderRobux, true), participantBOffer = Offer(t.RecipientId, t.RecipientRobux, false) };
    }

    [HttpGet("/_h/trades/v1/trades/{id:long}")]
    public async Task<object> DetailV1(long id)
    {
        var me = HttpContext.RequireUser();
        var t = await Load(id, me.Id);
        var users = await db.Users.AsNoTracking().Where(u => u.Id == t.SenderId || u.Id == t.RecipientId).ToDictionaryAsync(u => u.Id, u => new { id = u.Id, name = u.Username, displayName = u.DisplayName });
        object Offer(long uid, long robux, bool sender) => new
        {
            user = users.GetValueOrDefault(uid), robux,
            userAssets = t.Items.Where(i => i.IsSenderSide == sender).Select(i => new { id = i.Asset.Id, serialNumber = i.Asset.SerialNumber, assetId = i.Asset.CatalogItemId, name = i.Asset.Item.Name,
                recentAveragePrice = i.Asset.Item.RecentAveragePrice, originalPrice = i.Asset.Item.PriceRobux, assetStock = i.Asset.Item.TotalQuantity, membershipType = 0 }),
        };
        return new
        {
            offers = new[] { Offer(t.SenderId, t.SenderRobux, true), Offer(t.RecipientId, t.RecipientRobux, false) },
            id = t.Id, user = users.GetValueOrDefault(t.SenderId == me.Id ? t.RecipientId : t.SenderId),
            created = t.CreatedAt, expiration = t.ExpiresAt, isActive = t.Status == TradeStatus.Open, status = t.Status.ToString(),
        };
    }

    

    
    [HttpGet("/_h/trades/v2/users/{id:long}/tradableItems")]
    public async Task<object> Tradable(long id, [FromQuery] string? search, [FromQuery] string? sortOrder = "Desc", [FromQuery] int limit = 25, [FromQuery] string? cursor = null)
    {
        HttpContext.RequireUser();
        if (!await db.Users.AnyAsync(u => u.Id == id)) throw ApiException.BadRequest(1, "The user is invalid.");
        var copies = await db.UserAssets.AsNoTracking().Include(a => a.Item).Where(a => a.UserId == id && a.Collectible)
            .Where(a => search == null || EF.Functions.ILike(a.Item.Name, "%" + search + "%")).ToListAsync();
        var groups = copies.GroupBy(a => a.CatalogItemId)
            .Select(g => (Newest: g.Max(a => a.AcquiredAt), Item: g.First().Item, Copies: g.OrderBy(a => a.SerialNumber).ThenBy(a => a.Id).ToList()));
        groups = sortOrder == "Asc" ? groups.OrderBy(g => g.Newest) : groups.OrderByDescending(g => g.Newest);
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0; limit = Math.Clamp(limit, 1, 100);
        var page = groups.Skip(skip).Take(limit + 1).ToList();
        return new
        {
            userId = id,
            items = page.Take(limit).Select(g => new
            {
                collectibleItemId = g.Item.Id.ToString(), itemTarget = new { itemType = "Asset", targetId = g.Item.Id.ToString() }, itemName = g.Item.Name,
                originalPrice = g.Item.PriceRobux, recentAveragePrice = g.Item.RecentAveragePrice, assetStock = g.Item.TotalQuantity, instances = g.Copies.Select(Instance),
            }),
            nextPageCursor = page.Count > limit ? (skip + limit).ToString() : null,
        };
    }

    

    public record OfferRequest(long UserId, long Robux, List<string>? CollectibleItemInstanceIds);
    public record TradeRequestV2(OfferRequest SenderOffer, OfferRequest RecipientOffer);

    [HttpPost("/_h/trades/v2/trades/send")]
    public async Task<object> Send([FromBody] TradeRequestV2 req)
    {
        var me = HttpContext.RequireUser();
        var t = await Create(me.Id, req);
        return new { tradeId = t.Id };
    }

    [HttpPost("/_h/trades/v2/trades/{id:long}/counter")]
    public async Task<object> Counter(long id, [FromBody] TradeRequestV2 req)
    {
        var me = HttpContext.RequireUser();
        var old = await Load(id, me.Id);
        if (old.Status != TradeStatus.Open) throw ApiException.BadRequest(3, "The trade is inactive.");
        if (old.RecipientId != me.Id) throw ApiException.BadRequest(4, "Only the recipient can counter a trade.");
        if (req.RecipientOffer.UserId != old.SenderId) throw ApiException.BadRequest(5, "A counter offer must be sent to the original sender.");
        await using var tx = await db.Database.BeginTransactionAsync();
        old.Status = TradeStatus.Countered; old.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync();
        var t = await Create(me.Id, req);
        await tx.CommitAsync();
        return new { tradeId = t.Id };
    }

    async Task<Trade> Create(long me, TradeRequestV2 req)
    {
        if (req?.SenderOffer is null || req.RecipientOffer is null) throw ApiException.BadRequest(6, "The trade request should include offers.");
        if (req.SenderOffer.UserId != me) throw ApiException.BadRequest(7, "The first offer must be yours.");
        var them = req.RecipientOffer.UserId;
        if (them == me) throw ApiException.BadRequest(8, "You cannot trade with yourself.");
        if (!await db.Users.AnyAsync(u => u.Id == them)) throw ApiException.BadRequest(9, "The user is invalid.");
        if (!await Privacy.TradesWith(db, me, them)) throw ApiException.Forbidden(22, "You cannot trade with this user.");
        if (req.SenderOffer.Robux < 0 || req.RecipientOffer.Robux < 0) throw ApiException.BadRequest(10, "Invalid Robux amount.");
        var mine = await Instances(me, req.SenderOffer.CollectibleItemInstanceIds);
        var theirs = await Instances(them, req.RecipientOffer.CollectibleItemInstanceIds);
        if (mine.Count == 0 || theirs.Count == 0) throw ApiException.BadRequest(11, "Each side of a trade must include at least one item.");
        if (mine.Count > MaxItemsPerSide || theirs.Count > MaxItemsPerSide) throw ApiException.BadRequest(12, $"A trade can include at most {MaxItemsPerSide} items per side.");
        var balance = await db.Users.Where(u => u.Id == me).Select(u => u.Robux).SingleAsync();
        if (req.SenderOffer.Robux > balance) throw ApiException.BadRequest(13, "You do not have enough Robux for this trade.");
        var now = DateTime.UtcNow;
        var t = new Trade { SenderId = me, RecipientId = them, Status = TradeStatus.Open, SenderRobux = req.SenderOffer.Robux, RecipientRobux = req.RecipientOffer.Robux, CreatedAt = now, UpdatedAt = now, ExpiresAt = now + Lifetime };
        t.Items.AddRange(mine.Select(a => new TradeItem { UserAssetId = a, IsSenderSide = true }));
        t.Items.AddRange(theirs.Select(a => new TradeItem { UserAssetId = a, IsSenderSide = false }));
        db.Trades.Add(t); await db.SaveChangesAsync();
        return t;
    }

    
    async Task<List<long>> Instances(long userId, List<string>? ids)
    {
        var parsed = (ids ?? []).Select(s => long.TryParse(s, out var v) ? v : -1).Distinct().ToList();
        if (parsed.Any(v => v <= 0)) throw ApiException.BadRequest(14, "Invalid item.");
        var found = await db.UserAssets.Where(a => parsed.Contains(a.Id) && a.UserId == userId && a.Collectible).Select(a => a.Id).ToListAsync();
        if (found.Count != parsed.Count) throw ApiException.BadRequest(15, "One or more items are not tradable or no longer owned.");
        return parsed;
    }

    [HttpPost("/_h/trades/v1/trades/{id:long}/decline")]
    public async Task<object> Decline(long id)
    {
        var me = HttpContext.RequireUser();
        var t = await Load(id, me.Id);
        if (t.Status != TradeStatus.Open) throw ApiException.BadRequest(3, "The trade is inactive.");
        t.Status = TradeStatus.Declined; t.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync();
        return new { };
    }

    [HttpPost("/_h/trades/v1/trades/{id:long}/accept")]
    public async Task<object> Accept(long id)
    {
        var me = HttpContext.RequireUser();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var t = await Load(id, me.Id);
        if (t.Status != TradeStatus.Open) throw ApiException.BadRequest(3, "The trade is inactive.");
        if (t.RecipientId != me.Id) throw ApiException.BadRequest(16, "Only the recipient can accept a trade.");

        
        var stale = t.Items.Any(i => i.Asset.UserId != (i.IsSenderSide ? t.SenderId : t.RecipientId) || !i.Asset.Collectible);
        var balances = await db.Users.Where(u => u.Id == t.SenderId || u.Id == t.RecipientId).ToDictionaryAsync(u => u.Id, u => u.Robux);
        if (stale || balances[t.SenderId] < t.SenderRobux || balances[t.RecipientId] < t.RecipientRobux)
        {
            t.Status = TradeStatus.RejectedDueToError; t.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync(); await tx.CommitAsync();
            throw ApiException.BadRequest(17, "The trade can no longer be completed: an item or Robux is no longer available.");
        }

        foreach (var i in t.Items) { i.Asset.UserId = i.IsSenderSide ? t.RecipientId : t.SenderId; i.Asset.ResalePrice = null; } 
        async Task Pay(long from, long to, long amount)
        {
            if (amount <= 0) return;
            var received = (long)Math.Floor(amount * (1 - RobuxFee));
            await db.Users.Where(u => u.Id == from).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux - amount));
            await db.Users.Where(u => u.Id == to).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + received));
            db.Transactions.Add(new Transaction { UserId = from, Kind = TransactionKind.Trade, Description = $"Trade {t.Id}", Amount = -amount, CounterpartyUserId = to });
            db.Transactions.Add(new Transaction { UserId = to, Kind = TransactionKind.Trade, Description = $"Trade {t.Id}", Amount = received, CounterpartyUserId = from });
        }
        await Pay(t.SenderId, t.RecipientId, t.SenderRobux);
        await Pay(t.RecipientId, t.SenderId, t.RecipientRobux);
        t.Status = TradeStatus.Completed; t.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        
        foreach (var (uid, items) in new[] { (t.SenderId, t.Items.Where(i => i.IsSenderSide)), (t.RecipientId, t.Items.Where(i => !i.IsSenderSide)) })
            foreach (var itemId in items.Select(i => i.Asset.CatalogItemId).Distinct())
                if (!await db.UserAssets.AnyAsync(a => a.UserId == uid && a.CatalogItemId == itemId))
                    await db.UserWornItems.Where(w => w.UserId == uid && w.CatalogItemId == itemId).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return new { };
    }
}
