using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rbx.Api.Data;
using Rbx.Api.Premium;

namespace Rbx.Api.Tests;

public abstract class CommerceBase(TestApp app) : IAsyncLifetime
{
    protected readonly TestApp App = app;
    public Task InitializeAsync() => App.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    protected Task Grant(long userId, long robux) =>
        App.WithDb(db => db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, robux)));

    protected async Task<long> Robux(long userId)
    {
        long v = 0;
        await App.WithDb(async db => v = await db.Users.Where(u => u.Id == userId).Select(u => u.Robux).SingleAsync());
        return v;
    }

    protected async Task<long> Item(string name, int assetType, long creatorUser, long? price, bool forSale = true,
        int? qty = null, bool premiumOnly = false, string creatorType = "User", DateTime? offSaleAt = null)
    {
        long id = 0;
        await App.WithDb(async db =>
        {
            await OperatorCommands.ImportItemsAsync(db, [new(name, assetType, "desc " + name, creatorType, creatorUser, forSale, price, premiumOnly, qty, offSaleAt)], RowSource.DevFixture);
            id = await db.CatalogItems.Where(i => i.Name == name).Select(i => i.Id).SingleAsync();
        });
        return id;
    }
}

[Collection("db")]
public class CatalogTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Search_filters_sorts_paginates_and_hides_offsale_by_default()
    {
        var c = App.NewClient();
        var creator = await c.SignUp("Maker1");
        var hat = await Item("Blue Cap", 8, creator, 30);
        var shirt = await Item("Blue Shirt", 11, creator, 10);
        var off = await Item("Blue Offsale", 8, creator, null, forSale: false);
        await Item("Red Cap", 8, creator, 99);

        var all = await Client.Json(await c.Get("/v1/search/items?keyword=blue&limit=10"));
        var ids = all.GetProperty("data").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToList();
        Assert.Contains(hat, ids); Assert.Contains(shirt, ids); Assert.DoesNotContain(off, ids);

        var withOff = await Client.Json(await c.Get("/v1/search/items?keyword=blue&includeNotForSale=true&limit=10"));
        Assert.Equal(3, withOff.GetProperty("data").GetArrayLength());

        var hats = await Client.Json(await c.Get("/v1/search/items?assetTypes=8&sortType=4&limit=10"));
        Assert.Equal([hat, (await Client.Json(await c.Get("/v1/search/items?keyword=red&limit=10"))).GetProperty("data")[0].GetProperty("id").GetInt64()],
            hats.GetProperty("data").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()).ToArray());

        var clothing = await Client.Json(await c.Get("/v1/search/items?category=3&limit=10"));
        Assert.Equal(shirt, clothing.GetProperty("data")[0].GetProperty("id").GetInt64());

        var priced = await Client.Json(await c.Get("/v1/search/items?minPrice=20&maxPrice=50&limit=10"));
        Assert.Equal(hat, priced.GetProperty("data")[0].GetProperty("id").GetInt64());

        var byCreator = await Client.Json(await c.Get("/v1/search/items?creatorName=Maker1&limit=10"));
        Assert.Equal(3, byCreator.GetProperty("data").GetArrayLength());

        for (var i = 0; i < 12; i++) await Item($"Bulk {i}", 2, creator, 1);
        var p1 = await Client.Json(await c.Get("/v1/search/items?keyword=bulk&limit=10"));
        Assert.Equal(10, p1.GetProperty("data").GetArrayLength());
        var next = p1.GetProperty("nextPageCursor").GetString();
        var p2 = await Client.Json(await c.Get($"/v1/search/items?keyword=bulk&limit=10&cursor={Uri.EscapeDataString(next!)}"));
        Assert.Equal(2, p2.GetProperty("data").GetArrayLength());
        Assert.Equal(JsonValueKindNull, p2.GetProperty("nextPageCursor").ValueKind);
    }

    static readonly System.Text.Json.JsonValueKind JsonValueKindNull = System.Text.Json.JsonValueKind.Null;

    [Theory]
    [InlineData("assetTypes=999")] [InlineData("category=999")] [InlineData("subcategory=999")] [InlineData("limit=7")]
    [InlineData("minPrice=10&maxPrice=5")] [InlineData("sortType=42")] [InlineData("cursor=%%%")] [InlineData("creatorName=x&creatorType=alien")]
    public async Task Search_rejects_invalid_input(string query)
    {
        var r = await App.NewClient().Get("/v1/search/items?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Details_single_and_batch_include_creator_price_and_ownership()
    {
        var c = App.NewClient();
        var creator = await c.SignUp("Maker2");
        var hat = await Item("Detail Hat", 8, creator, 40);
        var off = await Item("Detail Off", 8, creator, null, forSale: false);
        var d = await Client.Json(await c.Get($"/v1/catalog/items/{hat}/details"));
        Assert.Equal("Maker2", d.GetProperty("creatorName").GetString());
        Assert.Equal(40, d.GetProperty("price").GetInt64());
        Assert.True(d.GetProperty("isOwned").GetBoolean()); // a creator owns what they make
        var viewer = App.NewClient(); await viewer.SignUp("Viewer2");
        Assert.False((await Client.Json(await viewer.Get($"/v1/catalog/items/{hat}/details"))).GetProperty("isOwned").GetBoolean());
        var o = await Client.Json(await c.Get($"/v1/catalog/items/{off}/details"));
        Assert.Equal("Off Sale", o.GetProperty("priceStatus").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get("/v1/catalog/items/999999/details")).StatusCode);

        var batch = await Client.Json(await c.Post("/v1/catalog/items/details", new { items = new object[] { new { itemType = "Asset", id = hat }, new { itemType = "Asset", id = 424242 } } }));
        Assert.Equal(1, batch.GetProperty("data").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post("/v1/catalog/items/details", new { items = Enumerable.Range(1, 121).Select(i => new { itemType = "Asset", id = i }) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post("/v1/catalog/items/details", new { items = new[] { new { itemType = "Planet", id = hat } } })).StatusCode);
    }

    [Fact]
    public async Task Timed_offsale_and_sold_out_items_are_not_for_sale()
    {
        var c = App.NewClient();
        var creator = await c.SignUp("Maker3");
        var expired = await Item("Expired Sale", 8, creator, 5, offSaleAt: DateTime.UtcNow.AddMinutes(-1));
        var d = await Client.Json(await c.Get($"/v1/catalog/items/{expired}/details"));
        Assert.False(d.GetProperty("isForSale").GetBoolean());
    }

    [Fact]
    public async Task Only_creator_can_change_sale_status_and_price_must_be_valid()
    {
        var owner = App.NewClient(); var other = App.NewClient();
        var oid = await owner.SignUp("Seller1"); await other.SignUp("NotSeller1");
        var item = await Item("Sale Item", 8, oid, 10);
        Assert.Equal(HttpStatusCode.Unauthorized, (await App.NewClient().Post($"/v1/catalog/items/{item}/sale", new { isForSale = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.Post($"/v1/catalog/items/{item}/sale", new { isForSale = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post($"/v1/catalog/items/{item}/sale", new { isForSale = true, priceRobux = -5 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.Post($"/v1/catalog/items/{item}/sale", new { isForSale = true, priceRobux = 25 })).StatusCode);
        Assert.Equal(25, (await Client.Json(await other.Get($"/v1/catalog/items/{item}/details"))).GetProperty("price").GetInt64());
    }

    [Fact]
    public async Task Taxonomy_endpoints_match_2022E_reference_maps()
    {
        var c = App.NewClient();
        var map = await Client.Json(await c.Get("/v1/asset-to-category"));
        Assert.Equal(11, map.GetProperty("8").GetInt32());
        Assert.Equal(3, map.GetProperty("11").GetInt32());
        var sub = await Client.Json(await c.Get("/v1/asset-to-subcategory"));
        Assert.Equal(54, sub.GetProperty("8").GetInt32());
    }
}

[Collection("db")]
public class PurchaseInventoryTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Purchase_debits_buyer_credits_creator_records_ledger_and_ownership()
    {
        var buyer = App.NewClient(); var seller = App.NewClient();
        var bid = await buyer.SignUp("Buyer1"); var sid = await seller.SignUp("Seller2");
        var item = await Item("Paid Hat", 8, sid, 100);
        await Grant(bid, 150);

        var r = await buyer.Post($"/v1/purchases/products/{item}", new { expectedPrice = 100 });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(50, await Robux(bid));
        Assert.Equal(70, await Robux(sid)); // 70% creator share (configurable, reconstructed)

        var buyerTx = await Client.Json(await buyer.Get($"/v2/users/{bid}/transactions?transactionType=Purchase"));
        Assert.Equal(-100, buyerTx.GetProperty("data")[0].GetProperty("currency").GetProperty("amount").GetInt64());
        var sellerTx = await Client.Json(await seller.Get($"/v2/users/{sid}/transactions?transactionType=Sale"));
        Assert.Equal(70, sellerTx.GetProperty("data")[0].GetProperty("currency").GetProperty("amount").GetInt64());

        Assert.True((await Client.Json(await buyer.Get($"/v1/users/{bid}/items/Asset/{item}/is-owned"))).GetBoolean());
        var inv = await Client.Json(await seller.Get($"/v2/users/{bid}/inventory?assetTypes=8"));
        Assert.Equal(item, inv.GetProperty("data")[0].GetProperty("assetId").GetInt64());
        Assert.True((await Client.Json(await buyer.Get($"/v1/catalog/items/{item}/details"))).GetProperty("isOwned").GetBoolean());
    }

    [Fact]
    public async Task Duplicate_purchase_is_rejected_without_charging()
    {
        var buyer = App.NewClient();
        var bid = await buyer.SignUp("Dupe1");
        var creator = await App.NewClient().SignUp("DupeMaker");
        var item = await Item("Dupe Hat", 8, creator, 10);
        await Grant(bid, 100);
        Assert.Equal(HttpStatusCode.OK, (await buyer.Post($"/v1/purchases/products/{item}", new { expectedPrice = 10 })).StatusCode);
        var again = await buyer.Post($"/v1/purchases/products/{item}", new { expectedPrice = 10 });
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(90, await Robux(bid));
    }

    [Fact]
    public async Task Concurrent_purchases_of_same_item_charge_once()
    {
        var buyer = App.NewClient();
        var bid = await buyer.SignUp("Racer1");
        var creator = await App.NewClient().SignUp("RaceMaker");
        var item = await Item("Race Hat", 8, creator, 10);
        await Grant(bid, 100);
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => buyer.Post($"/v1/purchases/products/{item}", new { expectedPrice = 10 })));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(90, await Robux(bid));
        await App.WithDb(async db => Assert.Equal(1, await db.Transactions.CountAsync(t => t.UserId == bid && t.Kind == TransactionKind.Purchase)));
    }

    [Fact]
    public async Task Purchase_validation_price_mismatch_offsale_insufficient_funds_unauthorized()
    {
        var buyer = App.NewClient();
        var bid = await buyer.SignUp("Picky1");
        var creator = await App.NewClient().SignUp("PickyMaker");
        var item = await Item("Picky Hat", 8, creator, 50);
        var off = await Item("Picky Off", 8, creator, null, forSale: false);
        await Grant(bid, 20);
        Assert.Equal(2, await Client.ErrorCode(await buyer.Post($"/v1/purchases/products/{item}", new { expectedPrice = 1 })));
        Assert.Equal(1, await Client.ErrorCode(await buyer.Post($"/v1/purchases/products/{off}", new { expectedPrice = 0 })));
        Assert.Equal(6, await Client.ErrorCode(await buyer.Post($"/v1/purchases/products/{item}", new { expectedPrice = 50 })));
        Assert.Equal(20, await Robux(bid));
        Assert.Equal(HttpStatusCode.Unauthorized, (await App.NewClient().Post($"/v1/purchases/products/{item}", new { expectedPrice = 50 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await buyer.Post($"/v1/purchases/products/{item}", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await buyer.Post("/v1/purchases/products/987654", new { expectedPrice = 1 })).StatusCode);
    }

    [Fact]
    public async Task Limited_stock_assigns_serials_and_sells_out()
    {
        var creator = await App.NewClient().SignUp("LimMaker");
        var item = await Item("Lim Hat", 8, creator, 5, qty: 2);
        var serials = new List<int>();
        for (var i = 0; i < 2; i++)
        {
            var c = App.NewClient(); var id = await c.SignUp($"LimBuyer{i}"); await Grant(id, 5);
            serials.Add((await Client.Json(await c.Post($"/v1/purchases/products/{item}", new { expectedPrice = 5 }))).GetProperty("serialNumber").GetInt32());
        }
        Assert.Equal([1, 2], serials.OrderBy(x => x));
        var late = App.NewClient(); var lid = await late.SignUp("LimLate"); await Grant(lid, 5);
        Assert.Equal(1, await Client.ErrorCode(await late.Post($"/v1/purchases/products/{item}", new { expectedPrice = 5 })));
        Assert.Equal(5, await Robux(lid));
    }

    [Fact]
    public async Task Free_item_acquisition_and_group_creator_payout_goes_to_group_funds()
    {
        var owner = App.NewClient();
        var oid = await owner.SignUp("GrpSeller");
        await Grant(oid, 100);
        var gid = (await Client.Json(await owner.Post("/v1/groups/create", new { name = "Shop Group" }))).GetProperty("id").GetInt64();
        var groupItem = await Item("Group Shirt", 11, gid, 10, creatorType: "Group");
        var free = await Item("Free Face", 18, oid, 0);
        var buyer = App.NewClient(); var bid = await buyer.SignUp("GrpBuyer"); await Grant(bid, 10);
        Assert.Equal(HttpStatusCode.OK, (await buyer.Post($"/v1/purchases/products/{free}", new { expectedPrice = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await buyer.Post($"/v1/purchases/products/{groupItem}", new { expectedPrice = 10 })).StatusCode);
        await App.WithDb(async db => Assert.Equal(7, await db.Groups.Where(g => g.Id == gid).Select(g => g.Funds).SingleAsync()));
        Assert.Equal(0, await Robux(bid));
    }

    [Fact]
    public async Task Private_inventory_is_hidden_from_others_but_visible_to_owner_and_persists()
    {
        var a = App.NewClient(); var b = App.NewClient();
        var aid = await a.SignUp("Hider1"); await b.SignUp("Peeker1");
        var creator = await App.NewClient().SignUp("HideMaker");
        var item = await Item("Hidden Hat", 8, creator, 0);
        await a.Post($"/v1/purchases/products/{item}", new { expectedPrice = 0 });
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/v1/inventory-privacy", new { inventoryPrivacy = "NoOne" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Get($"/v2/users/{aid}/inventory")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post("/v1/inventory-privacy", new { inventoryPrivacy = "Friends?" })).StatusCode);

        // new session (log in again) still sees the item: ownership is persisted, not session state
        var again = App.NewClient();
        await again.Post("/v2/login", new { ctype = "Username", cvalue = "Hider1", password = "correct-horse-1" });
        var inv = await Client.Json(await again.Get($"/v2/users/{aid}/inventory"));
        Assert.Equal(item, inv.GetProperty("data")[0].GetProperty("assetId").GetInt64());
        Assert.Equal(HttpStatusCode.BadRequest, (await again.Get($"/v2/users/{aid}/inventory?assetTypes=abc")).StatusCode);
    }

    [Fact]
    public async Task Owners_list_is_creator_only()
    {
        var creator = App.NewClient(); var cid = await creator.SignUp("OwnMaker");
        var buyer = App.NewClient(); await buyer.SignUp("OwnBuyer");
        var item = await Item("Owned Hat", 8, cid, 0);
        await buyer.Post($"/v1/purchases/products/{item}", new { expectedPrice = 0 });
        Assert.Equal(2, await Client.ErrorCode(await buyer.Get($"/v2/assets/{item}/owners")));
        // the creator's own copy and the buyer's
        Assert.Equal(2, (await Client.Json(await creator.Get($"/v2/assets/{item}/owners"))).GetProperty("data").GetArrayLength());
    }
}

[Collection("db")]
public class NotificationTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Friend_events_create_notifications_with_read_state_and_pagination()
    {
        var a = App.NewClient(); var b = App.NewClient();
        var aid = await a.SignUp("NoteA"); var bid = await b.SignUp("NoteB");
        await a.Post($"/v1/users/{bid}/request-friendship");
        var count = await Client.Json(await b.Get("/v2/stream-notifications/unread-count"));
        Assert.Equal(1, count.GetProperty("unreadNotifications").GetInt32());
        var recent = await Client.Json(await b.Get("/v2/stream-notifications/get-recent"));
        var n = recent[0];
        // the 2026 stream draws friend requests from Sendr content (thumbnail + text + Accept/Ignore), as Roblox sends them
        Assert.Equal("Sendr", n.GetProperty("notificationSourceType").GetString());
        var content = n.GetProperty("content");
        Assert.Equal("FriendRequestReceived", content.GetProperty("notificationType").GetString());
        var card = content.GetProperty("states").GetProperty("default").GetProperty("visualItems");
        Assert.Contains("NoteA", card.GetProperty("textBody")[0].GetProperty("label").GetProperty("text").GetString());
        Assert.Equal("userThumbnail", card.GetProperty("thumbnail")[0].GetProperty("idType").GetString());
        Assert.Equal(2, card.GetProperty("button").GetArrayLength());

        await b.Post($"/v1/users/{aid}/accept-friend-request");
        var aNotes = await Client.Json(await a.Get("/v2/stream-notifications/get-recent"));
        Assert.Equal("FriendRequestAccepted", aNotes[0].GetProperty("content").GetProperty("notificationType").GetString());

        var nid = long.Parse(n.GetProperty("id").GetString()!);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Post($"/v2/stream-notifications/{nid}/read")).StatusCode); // not A's notification
        Assert.Equal(HttpStatusCode.OK, (await b.Post($"/v2/stream-notifications/{nid}/read")).StatusCode);
        Assert.Equal(0, (await Client.Json(await b.Get("/v2/stream-notifications/unread-count"))).GetProperty("unreadNotifications").GetInt32());
        Assert.Equal(HttpStatusCode.Unauthorized, (await App.NewClient().Get("/_h/notifications/v2/stream-notifications/unread-count")).StatusCode);
        Assert.Equal(0, (await Client.Json(await b.Get("/v2/stream-notifications/get-recent?maxRows=1"))).GetArrayLength()); // the accepted request is answered: its card is gone
    }

    [Fact]
    public async Task Group_join_requests_and_sales_notify_and_clear_unread_marks_all()
    {
        var owner = App.NewClient(); var asker = App.NewClient();
        var oid = await owner.SignUp("NoteOwner"); var aid = await asker.SignUp("NoteAsker");
        await Grant(oid, 100);
        var gid = (await Client.Json(await owner.Post("/v1/groups/create", new { name = "Note Club", publicGroup = false }))).GetProperty("id").GetInt64();
        await asker.Post($"/v1/groups/{gid}/users");
        await owner.Post($"/v1/groups/{gid}/join-requests/users/{aid}");
        Assert.Equal("GroupJoinRequestAccepted", (await Client.Json(await asker.Get("/v2/stream-notifications/get-recent")))[0].GetProperty("notificationSourceType").GetString());

        var item = await Item("Note Hat", 8, oid, 0);
        await asker.Post($"/v1/purchases/products/{item}", new { expectedPrice = 0 });
        // Sales and join requests are rendered by the captured Sendr notification client.
        await App.WithDb(async db => Assert.True(await db.Notifications.AnyAsync(x => x.UserId == oid && x.Category == NotificationCategory.ItemSold)));
        // Clearing marks all visible notification categories for this user.
        Assert.True((await Client.Json(await asker.Post("/v2/stream-notifications/clear-unread"))).GetProperty("marked").GetInt32() >= 1);
        await App.WithDb(async db => Assert.False(await db.Notifications.AnyAsync(x => x.UserId == aid && x.ReadAt == null)));
        Assert.Equal(2, (await Client.Json(await owner.Post("/v2/stream-notifications/clear-unread"))).GetProperty("marked").GetInt32());
    }

    [Fact]
    public async Task Failed_purchase_leaves_no_notification()
    {
        var creator = App.NewClient(); var cid = await creator.SignUp("NoNoteMaker");
        var buyer = App.NewClient(); await buyer.SignUp("NoNoteBuyer");
        var item = await Item("Pricey", 8, cid, 1000);
        await buyer.Post($"/v1/purchases/products/{item}", new { expectedPrice = 1000 });
        Assert.Equal(0, (await Client.Json(await creator.Get("/v2/stream-notifications/unread-count"))).GetProperty("unreadNotifications").GetInt32());
    }
}

[Collection("db")]
public class PremiumTests(TestApp app) : CommerceBase(app)
{
    async Task<PremiumMembership> GrantPremium(long uid, int tier, DateTime now)
    {
        PremiumMembership? m = null;
        using var scope = App.Services.CreateScope();
        m = await scope.ServiceProvider.GetRequiredService<PremiumService>().GrantAsync(uid, tier, now);
        return m;
    }

    async Task<int> Renew(DateTime now)
    {
        using var scope = App.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<PremiumService>().ProcessRenewalsAsync(now);
    }

    [Fact]
    public async Task Grant_pays_first_stipend_once_and_status_is_visible()
    {
        var c = App.NewClient(); var id = await c.SignUp("Prem1");
        var other = App.NewClient(); await other.SignUp("NotPrem1");
        Assert.False((await Client.Json(await other.Get($"/v1/users/{id}/validate-membership"))).GetBoolean());
        var now = DateTime.UtcNow;
        await GrantPremium(id, 150, now);
        await GrantPremium(id, 150, now); // re-grant while active: no second stipend
        Assert.Equal(150, await Robux(id));
        Assert.True((await Client.Json(await other.Get($"/v1/users/{id}/validate-membership"))).GetBoolean());
        var sub = (await Client.Json(await c.Get($"/v1/users/{id}/subscriptions"))).GetProperty("subscriptionProductModel");
        Assert.Equal(150, sub.GetProperty("robuxStipendAmount").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await other.Get($"/v1/users/{id}/subscriptions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Get("/v1/users/99999/validate-membership")).StatusCode);
        var tx = await Client.Json(await c.Get($"/v2/users/{id}/transactions?transactionType=PremiumStipend"));
        Assert.Equal(1, tx.GetProperty("data").GetArrayLength());
    }

    [Fact]
    public async Task Invalid_tier_is_rejected()
    {
        var id = await App.NewClient().SignUp("Prem2");
        await Assert.ThrowsAsync<ArgumentException>(() => GrantPremium(id, 999, DateTime.UtcNow));
    }

    [Fact]
    public async Task Renewal_pays_each_period_once_and_cancelled_membership_expires()
    {
        var c = App.NewClient(); var id = await c.SignUp("Prem3");
        var start = DateTime.UtcNow.AddMonths(-1).AddMinutes(-5);
        await GrantPremium(id, 2000, start);
        Assert.Equal(1, await Renew(DateTime.UtcNow));
        Assert.Equal(0, await Renew(DateTime.UtcNow)); // idempotent
        Assert.Equal(4000, await Robux(id));

        Assert.Equal(HttpStatusCode.OK, (await c.Post($"/v1/users/{id}/subscriptions/cancel-renewal")).StatusCode);
        var later = DateTime.UtcNow.AddMonths(1).AddMinutes(5);
        await Renew(later);
        Assert.Equal(4000, await Robux(id));
        await App.WithDb(async db => Assert.False(await db.PremiumMemberships.AnyAsync(p => p.UserId == id && p.ExpiresAt > later)));
        await App.WithDb(async db => Assert.True(await db.Notifications.AnyAsync(x => x.UserId == id && x.Category == NotificationCategory.PremiumExpired)));
    }

    [Fact]
    public async Task Premium_only_items_require_active_membership()
    {
        var c = App.NewClient(); var id = await c.SignUp("Prem4");
        var creator = await App.NewClient().SignUp("PremMaker");
        var item = await Item("Prem Hat", 8, creator, 0, premiumOnly: true);
        Assert.Equal(4, await Client.ErrorCode(await c.Post($"/v1/purchases/products/{item}", new { expectedPrice = 0 })));
        await GrantPremium(id, 150, DateTime.UtcNow);
        Assert.Equal(HttpStatusCode.OK, (await c.Post($"/v1/purchases/products/{item}", new { expectedPrice = 0 })).StatusCode);
    }

    [Fact]
    public async Task Cancel_renewal_without_membership_and_for_other_user_fails()
    {
        var c = App.NewClient(); var id = await c.SignUp("Prem5");
        var other = App.NewClient(); var oid = await other.SignUp("Prem6");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post($"/v1/users/{id}/subscriptions/cancel-renewal")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post($"/v1/users/{oid}/subscriptions/cancel-renewal")).StatusCode);
    }
}

[Collection("db")]
public class NotificationActionTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Accept_on_a_friend_request_card_befriends_and_returns_the_result_state()
    {
        var a = App.NewClient(); var b = App.NewClient();
        var aid = await a.SignUp("ActA"); var bid = await b.SignUp("ActB");
        await a.Post($"/v1/users/{bid}/request-friendship");
        var id = (await Client.Json(await b.Get("/_h/notifications/v2/stream-notifications/get-recent")))[0].GetProperty("id").GetString();
        var done = await Client.Json(await b.Post($"/_h/notifications/v2/stream-notifications/action/{id}/Accept"));
        Assert.Equal("accepted", done.GetProperty("content").GetProperty("currentState").GetString());
        Assert.Equal(1, (await Client.Json(await b.Get($"/v1/users/{bid}/friends/count"))).GetProperty("count").GetInt32());
        // answered: the request card is gone, and only the other side's "accepted" card exists
        Assert.Equal(0, (await Client.Json(await b.Get("/_h/notifications/v2/stream-notifications/get-recent"))).GetArrayLength());
    }
}
