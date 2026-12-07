using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class Pages2026ApiController(AppDb db) : ControllerBase
{
    static readonly Lazy<JsonObject> Config = new(() =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "platform-config-2026.json")))!.AsObject());
    IActionResult Recorded(string key) => Content(Config.Value[key]?.ToJsonString() ?? "{}", "application/json");

    
    [HttpGet("/_h/inventory/v1/users/{id:long}/categories")] public IActionResult Categories(long id) => Recorded("/inventory/v1/categories");
    [HttpGet("/_h/inventory/v1/users/{id:long}/categories/favorites")] public IActionResult FavCategories(long id) => Recorded("/inventory/v1/categories/favorites");

    
    [HttpGet("/_h/inventory/v2/users/{id:long}/inventory/{assetTypeId:int}")]
    public async Task<object> InventoryByType(long id, int assetTypeId, [FromQuery] int limit = 100, [FromQuery] string? cursor = null, [FromQuery] string sortOrder = "Desc")
    {
        var me = HttpContext.CurrentUserOrNull();
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id) ?? throw ApiException.BadRequest(1, "The user is invalid.");
        if (!await Privacy.SeesInventory(db, me?.Id, u)) throw ApiException.Forbidden(11, "You don't have permissions to view the specified user's inventory.");
        var q = db.UserAssets.AsNoTracking().Where(a => a.UserId == id && a.Item.AssetTypeId == assetTypeId);
        q = sortOrder == "Asc" ? q.OrderBy(a => a.Id) : q.OrderByDescending(a => a.Id);
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0; limit = Math.Clamp(limit, 1, 100);
        var rows = await q.Skip(skip).Take(limit + 1).Select(a => new { a.Id, a.CatalogItemId, a.Item.Name, a.SerialNumber, a.AcquiredAt, a.Collectible }).ToListAsync();
        return new
        {
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null, nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            data = rows.Take(limit).Select(r => new
            {
                userAssetId = r.Id, assetId = r.CatalogItemId, assetName = r.Name, collectibleItemId = (string?)null,
                collectibleItemInstanceId = r.Collectible ? r.Id.ToString() : null, serialNumber = r.SerialNumber,
                owner = new { userId = id, username = u.Username, buildersClubMembershipType = 0 }, created = r.AcquiredAt, updated = r.AcquiredAt,
            }),
        };
    }

    [HttpGet("/_h/catalog/v1/favorites/users/{id:long}/favorites/{assetTypeId:int}/assets")]
    public async Task<object> FavoriteAssets(long id, int assetTypeId, [FromQuery] int limit = 100, [FromQuery] string? cursor = null)
    {
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0; limit = Math.Clamp(limit, 1, 100);
        var rows = await db.ItemFavorites.AsNoTracking().Where(f => f.UserId == id).Join(db.CatalogItems.Where(i => i.AssetTypeId == assetTypeId), f => f.CatalogItemId, i => i.Id, (f, i) => new { i, f.CreatedAt })
            .OrderByDescending(x => x.CreatedAt).Skip(skip).Take(limit + 1).ToListAsync();
        var names = await Controllers.CatalogController.CreatorNames(db, rows.Select(r => r.i));
        return new
        {
            previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null, nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            data = rows.Take(limit).Select(r => Controllers.CatalogController.Details(r.i, names.GetValueOrDefault((r.i.CreatorType, r.i.CreatorTargetId), ""), DateTime.UtcNow)),
        };
    }

    [HttpGet("/_h/catalog/v2/recommendations/user-inventory")]
    public async Task<object> InventoryRecommendations([FromQuery] int assetTypeId, [FromQuery] int numItems = 6)
    {
        var items = await db.CatalogItems.AsNoTracking().Where(i => i.AssetTypeId == assetTypeId && i.IsForSale).OrderByDescending(i => i.FavoriteCount).Take(Math.Clamp(numItems, 1, 20)).ToListAsync();
        var names = await Controllers.CatalogController.CreatorNames(db, items);
        return new { data = items.Select(i => Controllers.CatalogController.Details(i, names.GetValueOrDefault((i.CreatorType, i.CreatorTargetId), ""), DateTime.UtcNow)) };
    }

    
    [HttpGet("/_h/itemconfiguration/v1/collectibles/check-item-configuration-access")] public object ConfigAccess() => new { isAllowed = false, deniedReason = 17 };
    [HttpGet("/_h/adconfiguration/v2/sponsored-campaigns/multi-get-can-user-sponsor")]
    public object CanSponsor([FromQuery] string? campaignTargetIds) => (campaignTargetIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToDictionary(x => x, _ => false);
    [HttpGet("/_h/apis/showcases-api/v1/users/profile/robloxcollections-json")] public object Collections() => Array.Empty<object>();

    
    [HttpGet("/_h/avatar/v2/avatar/avatar")]
    [HttpGet("/_h/avatar/v2/avatar/avatar-fetch")]
    [HttpGet("/_h/avatar/v2/avatar/users/{userId:long}/avatar")]
    public async Task<object> AvatarV2()
    {
        
        var asked = RouteData.Values["userId"]?.ToString() ?? Request.Query["userId"].FirstOrDefault();
        long? userId = long.TryParse(asked, out var parsed) ? parsed : null;
        
        var id = userId ?? HttpContext.RequireUser().Id;
        if (userId is not null && !await db.Users.AnyAsync(u => u.Id == id)) return NotFound();
        var (a, worn) = await AvatarRender.StateAsync(db, id);
        string H(int c) => AvatarEditorApiController.HexOf(c);
        var (shirt, pants) = AvatarRender.DefaultClothing(a, worn.Select(w => w.Item));
        var dressed = new[] { (Id: shirt, Type: 11), (Id: pants, Type: 12) }.Where(d => d.Id is not null).Select(d => new { assetId = d.Id!.Value, assetTypeId = d.Type });
        if (userId is not null)
            return new
            {
                resolvedAvatarType = a.AvatarType,
                scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
                bodyColor3s = new { headColor3 = H(a.HeadColorId), torsoColor3 = H(a.TorsoColorId), rightArmColor3 = H(a.RightArmColorId), leftArmColor3 = H(a.LeftArmColorId), rightLegColor3 = H(a.RightLegColorId), leftLegColor3 = H(a.LeftLegColorId) },
                playerAvatarType = a.AvatarType,
                assets = worn.Select(w => new { id = w.Item.SourceAssetId ?? w.Item.Id, name = w.Item.Name, assetType = new { id = w.Item.AssetTypeId, name = AvatarController.TypeNames.GetValueOrDefault(w.Item.AssetTypeId, "Unknown") }, currentVersionId = 0 })
                    // the RCC reads "assets" first and ignores assetAndAssetTypeIds when it is present, so the default shirt and pants go here too
                    .Concat(dressed.Select(d => new { id = d.assetId, name = d.assetTypeId == 11 ? "Default Shirt" : "Default Pants", assetType = new { id = d.assetTypeId, name = d.assetTypeId == 11 ? "Shirt" : "Pants" }, currentVersionId = 0 })),
                
                assetAndAssetTypeIds = worn.Select(w => new { assetId = w.Item.SourceAssetId ?? w.Item.Id, assetTypeId = w.Item.AssetTypeId }).Concat(dressed),
                defaultShirtApplied = shirt is not null, defaultPantsApplied = pants is not null,
                emotes = Array.Empty<object>(),
            };
        return new
        {
            resolvedAvatarType = a.AvatarType,
            scales = new { height = a.Height, width = a.Width, head = a.Head, depth = a.Depth, proportion = a.Proportion, bodyType = a.BodyType },
            playerAvatarType = a.AvatarType,
            bodyColor3s = new { headColor3 = H(a.HeadColorId), torsoColor3 = H(a.TorsoColorId), rightArmColor3 = H(a.RightArmColorId), leftArmColor3 = H(a.LeftArmColorId), rightLegColor3 = H(a.RightLegColorId), leftLegColor3 = H(a.LeftLegColorId) },
            assets = worn.Select(w => new { id = w.Item.Id, name = w.Item.Name, assetType = new { id = w.Item.AssetTypeId, name = AvatarController.TypeNames.GetValueOrDefault(w.Item.AssetTypeId, "Unknown") }, currentVersionId = 0 }),
            defaultShirtApplied = shirt is not null, defaultPantsApplied = pants is not null, emotes = Array.Empty<object>(), equippedBackgroundAssetId = worn.Where(w => w.Item.AssetTypeId == ProfileBackgrounds.AssetType).Select(w => (long?)w.Item.Id).FirstOrDefault(),
        };
    }

    
    [HttpGet("/_h/avatar/v2/avatar/users/{userId:long}/outfits")]
    public async Task<object> OutfitsV2(long userId)
    {
        var rows = await db.UserOutfits.AsNoTracking().Where(o => o.UserId == userId).OrderByDescending(o => o.Id).Take(50).Select(o => new { o.Id, o.Name }).ToListAsync();
        return new { data = rows.Select(o => new { id = o.Id, name = o.Name, isEditable = true, outfitType = "Avatar" }), paginationToken = "" };
    }

    
    [HttpGet("/_h/groups/v1/groups/search/metadata")]
    public IActionResult GroupSearchMeta() => new JsonResult(new { SuggestedGroupKeywords = new[] { "All communities" }, ShowFriendsGroupsSort = false }, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = null });
    [HttpGet("/_h/groups/v1/groups/configuration/metadata")] public IActionResult GroupConfigMeta() => Recorded("/groups/v1/groups/configuration/metadata");
    [HttpGet("/_h/groups/v1/groups/{id:long}/product-features")] public IActionResult GroupFeatures(long id) => Recorded("/groups/v1/product-features");

    
    [HttpGet("/_h/games/v2/groups/{id:long}/gamesv2")]
    public async Task<object> GroupGames(long id, [FromQuery] int limit = 10)
    {
        var games = await db.Experiences.AsNoTracking().Where(e => e.CreatorType == CreatorType.Group && e.CreatorTargetId == id).OrderByDescending(e => e.Id).Take(Math.Clamp(limit, 1, 100)).ToListAsync();
        return new
        {
            previousPageCursor = (string?)null, nextPageCursor = (string?)null,
            data = games.Select(e => new { id = e.Id, name = e.Name, description = e.Description, creator = new { id = e.CreatorTargetId, type = "Group" },
                rootPlace = new { id = e.RootPlaceId, type = "Place" }, created = e.CreatedAt, updated = e.CreatedAt, placeVisits = 0 }),
        };
    }

    
    [HttpGet("/_h/apis/music-discovery/v1/experience-songs")] public object Songs() => new { };
    [HttpGet("/_h/apis/explore-api/v1/get-sort-ids")] public IActionResult SortIds() => Recorded("/explore-api/v1/get-sort-ids");
    [HttpGet("/_h/apis/asset-text-filter-settings/public/universe/{universeId:long}")] public object TextFilter(long universeId) => new { Profanity = false };
    [HttpGet("/_h/apis/experience-store/v1/universes/{universeId:long}/store")] public object Store(long universeId) => new { nextPageCursor = "", developerProducts = Array.Empty<object>() };

    
    
    [HttpGet("/_h/apis/search-api/omni-search")]
    public async Task<object> OmniSearch([FromQuery] string? searchQuery, [FromQuery] string? verticalType = null, [FromQuery] string? pageToken = null)
    {
        var q = (searchQuery ?? "").Trim();
        if (string.Equals(verticalType, "user", StringComparison.OrdinalIgnoreCase)) return await People(q, pageToken);
        var games = await db.Experiences.AsNoTracking().Where(e => q.Length == 0 || EF.Functions.ILike(e.Name, "%" + q + "%")).OrderByDescending(e => e.Id).Take(60).ToListAsync();
        var playing = Occupancy.For(HttpContext);
        return new
        {
            searchResults = games.Count == 0 ? Array.Empty<object>() : new object[]
            {
                new { contentGroupType = "Game", contents = games.Select(e => new
                {
                    universeId = e.Id, name = e.Name, description = e.Description, playerCount = playing(e.Id, e.RootPlaceId), totalUpVotes = 0, totalDownVotes = 0, emphasis = false, isSponsored = false,
                    nativeAdData = "", creatorName = "", creatorHasVerifiedBadge = false, creatorId = e.CreatorTargetId, rootPlaceId = e.RootPlaceId, minimumAge = 0,
                    ageRecommendationDisplayName = "", contentType = "Game", contentId = e.Id, defaultLayoutData = (object?)null,
                }), topicId = "" },
            },
            nextPageToken = "", filteredSearchQuery = q, vertical = "Game", sorts = (object?)null, paginationMethod = (object?)null,
        };
    }

    
    async Task<object> People(string q, string? pageToken)
    {
        const int size = 20;
        var skip = int.TryParse(pageToken, out var n) && n > 0 ? n : 0;
        var users = new List<object>();
        var more = false;
        if (q.Length is >= 1 and <= 50)
        {
            var pattern = "%" + Rbx.Api.Controllers.Like.Escape(q) + "%";
            var rows = await db.Users.AsNoTracking().Where(u => EF.Functions.ILike(u.Username, pattern, "\\") || EF.Functions.ILike(u.DisplayName, pattern, "\\"))
                .OrderByDescending(u => u.Username.ToLower() == q.ToLower()).ThenBy(u => u.Username.Length).ThenBy(u => u.Id)
                .Skip(skip).Take(size + 1).Select(u => new { u.Id, u.Username, u.DisplayName, u.HasVerifiedBadge }).ToListAsync();
            more = rows.Count > size;
            users.AddRange(rows.Take(size).Select(u => new
            {
                username = u.Username, displayName = u.DisplayName, previousUsernames = (string[]?)null, isPreviousUsernameMatch = false,
                hasVerifiedBadge = u.HasVerifiedBadge, contentType = "User", contentId = u.Id, defaultLayoutData = (object?)null,
            }));
        }
        return new
        {
            searchResults = users.Count == 0 ? Array.Empty<object>() : new object[] { new { contentGroupType = "User", contents = users, topicId = "" } },
            nextPageToken = more ? (skip + size).ToString() : "", filteredSearchQuery = q, vertical = "User", sorts = (object?)null, paginationMethod = "Scroll",
        };
    }

    [HttpGet("/_h/apis/games-autocomplete/v1/get-suggestion/{prefix}")]
    public async Task<object> GameSuggest(string prefix)
    {
        var names = await db.Experiences.AsNoTracking().Where(e => EF.Functions.ILike(e.Name, prefix + "%")).OrderBy(e => e.Name).Take(8).Select(e => e.Name).ToListAsync();
        return new { prefix, algorithmName = "site", entries = names.Select(n => new { type = 1, score = 0, universeId = 0, canonicalTitle = (string?)null, thumbnailUrl = (string?)null, searchQuery = n.ToLowerInvariant(), trendingSearchStartDateTime = (string?)null }) };
    }

    [HttpGet("/_h/apis/autocomplete-avatar/v2/suggest")]
    public async Task<object> AvatarSuggest([FromQuery] string? prefix, [FromQuery] int limit = 10)
    {
        var p = (prefix ?? "").Trim();
        var names = await db.CatalogItems.AsNoTracking().Where(i => EF.Functions.ILike(i.Name, p + "%")).OrderBy(i => i.Name).Select(i => i.Name).Distinct().Take(Math.Clamp(limit, 1, 20)).ToListAsync();
        return new { Args = new { Prefix = p, Limit = limit, Algo = (string?)null }, Data = names.Select((n, k) => new { Query = n.ToLowerInvariant(), Score = 1000 - k, Meta = (object?)null }) };
    }

    
    [HttpGet("/_h/accountsettings/v1/account/settings/account-country")]
    [HttpGet("/v1/account/settings/account-country")]
    public object Country() => new { value = new { countryName = "United States", subdivisionIso = (string?)null, localizedSubdivision = (string?)null, localizedName = "United States", countryId = 1 } };

    
    [HttpGet("/my/settings/json")]
    public async Task<IActionResult> SettingsJson()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().SingleAsync(x => x.Id == me.Id);
        var premium = await db.PremiumMemberships.AnyAsync(m => m.UserId == me.Id && m.ExpiresAt > DateTime.UtcNow);
        var o = Config.Value["/www/my/settings/json"]!.DeepClone().AsObject();
        o["UserId"] = u.Id; o["Name"] = u.Username; o["DisplayName"] = u.DisplayName; o["ClientIpAddress"] = "";
        o["AccountAgeInDays"] = (int)(DateTime.UtcNow - u.CreatedAt).TotalDays; o["IsPremium"] = premium; o["UserAbove13"] = !u.IsUnder13; o["CanTrade"] = true;
        
        o["IsEmailOnFile"] = u.Email is not null; o["IsEmailVerified"] = u.Email is not null;
        o["MyAccountSecurityModel"]!["TwoStepVerificationViewModel"]!["UserId"] = u.Id;
        // The two-step card wants a verified email before it lets a method be switched on. Ryzon's method sends its codes to the linked
        // Discord account, so a linked account passes that check (ChromeTrim reads IsDiscordLinked in the card; IsEmailOnFile above is untouched).
        var discordLinked = await db.EconomyAccounts.AsNoTracking().AnyAsync(a => a.UserId == me.Id && a.DiscordId != null);
        o["IsDiscordLinked"] = discordLinked;
        o["MyAccountSecurityModel"]!["IsTwoStepEnabled"] = await TwoStepController.IsEnabled(db, me.Id);
        o["MyAccountSecurityModel"]!["TwoStepVerificationViewModel"]!["IsEnabled"] = o["MyAccountSecurityModel"]!["IsTwoStepEnabled"]!.GetValue<bool>();
        return Content(o.ToJsonString(), "application/json");
    }

    [HttpGet("/_h/apis/transaction-records/v1/users/{id:long}/transaction-types")]
    public async Task<object> TransactionTypes(long id)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != id) throw ApiException.Forbidden(0, "Not authorized.");
        var kinds = await db.Transactions.Where(t => t.UserId == id).Select(t => t.Kind).Distinct().ToListAsync();
        bool H(params TransactionKind[] k) => kinds.Any(k.Contains);
        return new
        {
            HasPurchase = H(TransactionKind.Purchase, TransactionKind.ResalePurchase), HasSale = H(TransactionKind.Sale, TransactionKind.ResaleSale), HasAffiliatePayout = false, HasAffiliateSale = false,
            HasGroupPayout = H(TransactionKind.GroupPayout), HasCurrencyPurchase = H(TransactionKind.CurrencyPurchase), HasTradeRobux = H(TransactionKind.Trade), HasPremiumStipend = H(TransactionKind.PremiumStipend),
            HasEngagementPayout = false, HasGroupEngagementPayout = false, HasAdSpend = false, HasDevEx = false, HasPendingRobux = false, HasIndividualToGroup = false, HasCSAdjustment = H(TransactionKind.Adjustment),
            HasAdsRevsharePayout = false, HasGroupAdsRevsharePayout = false, HasSubscriptionsRevsharePayout = false, HasGroupSubscriptionsRevsharePayout = false, HasPublishingAdvanceRebates = false,
            HasLicensingPayment = false, HasTransfer = false, HasRobloxSelectTransfer = false, HasPrivateServerEngagementPayout = false, HasCreatorRewardsPayout = false, HasSubscriptionReferralPayout = false, HasGifts = false,
        };
    }

    
    [HttpGet("/_h/apis/transaction-records/v1/users/{id:long}/transaction-totals")]
    public async Task<object> TransactionTotals(long id, [FromQuery] string? timeFrame)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != id) throw ApiException.Forbidden(0, "Not authorized.");
        var since = timeFrame switch { "Day" => DateTime.UtcNow.AddDays(-1), "Week" => DateTime.UtcNow.AddDays(-7), "Month" => DateTime.UtcNow.AddDays(-30), "Year" => DateTime.UtcNow.AddDays(-365), _ => DateTime.MinValue };
        var t = await db.Transactions.Where(x => x.UserId == id && x.CreatedAt >= since).GroupBy(x => x.Kind).Select(g => new { g.Key, Sum = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Sum);
        long S(params TransactionKind[] k) => k.Sum(x => t.GetValueOrDefault(x));
        long sales = S(TransactionKind.Sale, TransactionKind.ResaleSale), purchases = S(TransactionKind.Purchase, TransactionKind.ResalePurchase);
        long tradeIn = await db.Transactions.Where(x => x.UserId == id && x.CreatedAt >= since && x.Kind == TransactionKind.Trade && x.Amount > 0).SumAsync(x => x.Amount);
        long tradeOut = await db.Transactions.Where(x => x.UserId == id && x.CreatedAt >= since && x.Kind == TransactionKind.Trade && x.Amount < 0).SumAsync(x => x.Amount);
        long inc = t.Values.Where(v => v > 0).Sum(), outg = t.Values.Where(v => v < 0).Sum();
        return new
        {
            salesTotal = sales, purchasesTotal = purchases, affiliateSalesTotal = 0, groupPayoutsTotal = S(TransactionKind.GroupPayout), currencyPurchasesTotal = S(TransactionKind.CurrencyPurchase),
            premiumStipendsTotal = S(TransactionKind.PremiumStipend), tradeSystemEarningsTotal = tradeIn, tradeSystemCostsTotal = tradeOut, premiumPayoutsTotal = 0, groupPremiumPayoutsTotal = 0,
            adSpendTotal = 0, developerExchangeTotal = 0, pendingRobuxTotal = 0, incomingRobuxTotal = inc, outgoingRobuxTotal = outg, individualToGroupTotal = 0,
            csAdjustmentTotal = S(TransactionKind.Adjustment), adsRevsharePayoutsTotal = 0, groupAdsRevsharePayoutsTotal = 0, subscriptionsRevshareTotal = 0, groupSubscriptionsRevshareTotal = 0,
            subscriptionsRevshareOutgoingTotal = 0, groupSubscriptionsRevshareOutgoingTotal = 0, publishingAdvanceRebatesTotal = 0, affiliatePayoutTotal = 0, licensingPaymentTotal = 0,
        };
    }

    [HttpGet("/_h/apis/account-management-api/graphql/AccountSettingsQuery/{hash}")]
    public object AccountSettingsQuery(string hash)
    {
        var me = HttpContext.RequireUser();
        return new { data = new { userById = new { settings = new { notifications = new { promotionalOffers = new { channels = new[] { new { channel = new { value = "Email" },
            preference = new { selectedOption = new Dictionary<string, object> { ["__typename"] = "BooleanSelection", ["value"] = "Disabled", ["enabled"] = false } } } } } } },
            id = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("User:" + me.Id)) } } };
    }

    [HttpGet("/_h/apis/fiat-paid-access-service/v1/purchase/check-by-user")] public object PaidAccess() => new { hasPurchases = false };

    
    [HttpGet("/_h/groups/v1/groups/search")]
    public async Task<object> GroupSearch([FromQuery] string? keyword, [FromQuery] int limit = 25, [FromQuery] string? cursor = null)
    {
        var k = (keyword ?? "").Trim();
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0; limit = Math.Clamp(limit, 1, 100);
        var pattern = "%" + Rbx.Api.Controllers.Like.Escape(k) + "%";
        var rows = await db.Groups.AsNoTracking().Where(g => k == "" || k == "All communities" || EF.Functions.ILike(g.Name, pattern, "\\"))
            .Select(g => new { g, Members = db.GroupMembers.Count(m => m.GroupId == g.Id) }).OrderByDescending(x => x.Members).ThenBy(x => x.g.Id).Skip(skip).Take(limit + 1).ToListAsync();
        return new
        {
            keyword = k, previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null, nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
            data = rows.Take(limit).Select(x => new { id = x.g.Id, name = x.g.Name, description = x.g.Description, memberCount = x.Members, previousName = (string?)null,
                publicEntryAllowed = x.g.JoinMode == JoinMode.Anyone, created = x.g.CreatedAt, updated = x.g.CreatedAt, hasVerifiedBadge = x.g.HasVerifiedBadge }),
        };
    }
}
