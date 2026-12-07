using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class ResaleTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task List_buy_moves_copy_pays_seller_and_sets_rap()
    {
        var s = App.NewClient(); var seller = await s.SignUp("SellerA");
        var b = App.NewClient(); var buyer = await b.SignUp("BuyerA");
        long item = 0, copy = 0;
        await App.WithDb(async db =>
        {
            var it = new CatalogItem { Name = "Classic Lim", AssetTypeId = 8, CreatorType = CreatorType.User, CreatorTargetId = seller, Limited = LimitedKind.Limited };
            db.CatalogItems.Add(it); await db.SaveChangesAsync();
            var ua = new UserAsset { UserId = seller, CatalogItemId = it.Id, Collectible = true };
            db.UserAssets.Add(ua); await db.SaveChangesAsync();
            await db.Users.Where(u => u.Id == buyer).ExecuteUpdateAsync(x => x.SetProperty(u => u.Robux, 1000));
            await db.Users.Where(u => u.Id == seller).ExecuteUpdateAsync(x => x.SetProperty(u => u.Robux, 0));
            (item, copy) = (it.Id, ua.Id);
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Send(new HttpMethod("PATCH"), $"/_h/economy/v1/assets/{item}/resellable-copies/{copy}", new { price = 10 })).StatusCode); // not theirs
        Assert.Equal(HttpStatusCode.OK, (await s.Send(new HttpMethod("PATCH"), $"/_h/economy/v1/assets/{item}/resellable-copies/{copy}", new { price = 500 })).StatusCode);
        var resellers = await Client.Json(await b.Get($"/_h/economy/v1/assets/{item}/resellers?limit=10"));
        Assert.Equal(500, resellers.GetProperty("data")[0].GetProperty("price").GetInt64());
        Assert.Equal(seller, resellers.GetProperty("data")[0].GetProperty("seller").GetProperty("id").GetInt64());
        Assert.Equal(500, (await Client.Json(await b.Get($"/v1/catalog/items/{item}/details"))).GetProperty("lowestResalePrice").GetInt64());

        // a stale price is refused; the right one buys the copy
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post($"/_h/economy/v1/purchases/products/{item}", new { expectedPrice = 400, expectedSellerId = seller, userAssetId = copy })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await b.Post($"/_h/economy/v1/purchases/products/{item}", new { expectedPrice = 500, expectedSellerId = seller, userAssetId = copy })).StatusCode);
        await App.WithDb(async db =>
        {
            var ua = await db.UserAssets.SingleAsync(x => x.Id == copy);
            Assert.Equal((buyer, (long?)null), (ua.UserId, ua.ResalePrice));
            Assert.Equal(500, (await db.CatalogItems.SingleAsync(i => i.Id == item)).RecentAveragePrice);
            Assert.Equal(350, await db.Users.Where(u => u.Id == seller).Select(u => u.Robux).SingleAsync());
            Assert.Equal(500, await db.Users.Where(u => u.Id == buyer).Select(u => u.Robux).SingleAsync());
        });
        var data = await Client.Json(await b.Get($"/_h/economy/v1/assets/{item}/resale-data"));
        Assert.Equal((500, 1), (data.GetProperty("recentAveragePrice").GetInt64(), data.GetProperty("sales").GetInt32()));
        Assert.Equal(1, data.GetProperty("priceDataPoints").GetArrayLength());
        var mine = await Client.Json(await b.Get($"/_h/economy/v1/assets/{item}/users/{buyer}/resale-copies"));
        Assert.Equal(copy, mine.GetProperty("data")[0].GetProperty("userAssetId").GetInt64());
        // take off sale
        Assert.Equal(HttpStatusCode.OK, (await b.Send(new HttpMethod("PATCH"), $"/_h/economy/v1/assets/{item}/resellable-copies/{copy}", new { price = 900 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await b.Send(new HttpMethod("PATCH"), $"/_h/economy/v1/assets/{item}/resellable-copies/{copy}", new { price = (long?)null })).StatusCode);
        Assert.Equal(0, (await Client.Json(await b.Get($"/_h/economy/v1/assets/{item}/resellers"))).GetProperty("data").GetArrayLength());
        Assert.Equal(550, Rbx.Api.Controllers.ResaleController.NextRap(500, 1000)); // 10% toward the sale price
    }

    [Fact]
    public async Task Limited_unique_sells_serials_until_sold_out_and_copies_can_be_collected()
    {
        var maker = App.NewClient(); var makerId = await maker.SignUp("LimMaker");
        var a = App.NewClient(); var first = await a.SignUp("LimFirst");
        var b = App.NewClient(); var second = await b.SignUp("LimSecond");
        var late = App.NewClient(); var third = await late.SignUp("LimLate");
        var item = await Item("Two Only", 8, makerId, 25, qty: 2);
        foreach (var id in new[] { first, second, third }) await Grant(id, 1000);

        var one = await Client.Json(await a.Post($"/v1/purchases/products/{item}", new { expectedPrice = 25 }));
        Assert.True(one.GetProperty("purchased").GetBoolean());
        Assert.Equal(1, one.GetProperty("serialNumber").GetInt32());
        var two = await Client.Json(await b.Post($"/v1/purchases/products/{item}", new { expectedPrice = 25 }));
        Assert.Equal(2, two.GetProperty("serialNumber").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await late.Post($"/v1/purchases/products/{item}", new { expectedPrice = 25 })).StatusCode); // sold out

        // the second buyer lists their copy; the first collects it as well, but nobody buys their own
        var copy = two.GetProperty("userAssetId").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await b.Send(new HttpMethod("PATCH"), $"/_h/economy/v1/assets/{item}/resellable-copies/{copy}", new { price = 40 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post($"/v1/purchases/products/{item}", new { expectedPrice = 40, userAssetId = copy })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post($"/v1/purchases/products/{item}", new { userAssetId = copy })).StatusCode); // no price
        Assert.Equal(HttpStatusCode.OK, (await a.Post($"/v1/purchases/products/{item}", new { expectedPrice = 40, userAssetId = copy })).StatusCode);

        var held = (await Client.Json(await a.Get($"/v1/users/{first}/assets/collectibles?limit=10"))).GetProperty("data");
        Assert.Equal(new[] { 2, 1 }, held.EnumerateArray().Select(x => x.GetProperty("serialNumber").GetInt32()).ToArray());
        Assert.Equal(40, held[0].GetProperty("recentAveragePrice").GetInt64());
        Assert.Equal(2, held[0].GetProperty("assetStock").GetInt32());
        await App.WithDb(async db => Assert.Equal(1, await db.Transactions.CountAsync(t => t.UserId == second && t.Kind == TransactionKind.ResaleSale)));
    }
}
