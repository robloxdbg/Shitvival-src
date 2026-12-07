using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class TradesTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Send_list_accept_swaps_collectible_copies_and_rejects_stale_trades()
    {
        var a = App.NewClient(); var me = await a.SignUp("TraderA");
        var b = App.NewClient(); var them = await b.SignUp("TraderB");
        long mine = 0, theirs = 0, plain = 0;
        await App.WithDb(async db =>
        {
            var lim = new CatalogItem { Name = "Lim A", AssetTypeId = 8, CreatorType = CreatorType.User, CreatorTargetId = me, Limited = LimitedKind.Limited };
            var limU = new CatalogItem { Name = "Lim U", AssetTypeId = 8, CreatorType = CreatorType.User, CreatorTargetId = me, Limited = LimitedKind.LimitedUnique, TotalQuantity = 5 };
            var nonLim = new CatalogItem { Name = "Plain", AssetTypeId = 8, CreatorType = CreatorType.User, CreatorTargetId = me };
            db.CatalogItems.AddRange(lim, limU, nonLim); await db.SaveChangesAsync();
            var x = new UserAsset { UserId = me, CatalogItemId = lim.Id, Collectible = true };
            var y = new UserAsset { UserId = them, CatalogItemId = limU.Id, Collectible = true, SerialNumber = 1 };
            var z = new UserAsset { UserId = me, CatalogItemId = nonLim.Id };
            db.UserAssets.AddRange(x, y, z); await db.SaveChangesAsync();
            (mine, theirs, plain) = (x.Id, y.Id, z.Id);
        });
        object Req(params long[][] ids) => new
        {
            senderOffer = new { userId = me, robux = 0, collectibleItemInstanceIds = ids[0].Select(i => i.ToString()) },
            recipientOffer = new { userId = them, robux = 0, collectibleItemInstanceIds = ids[1].Select(i => i.ToString()) },
        };
        // non-collectible copies cannot be traded; each side needs an item
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post("/_h/trades/v2/trades/send", Req([plain], [theirs]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post("/_h/trades/v2/trades/send", Req([mine], []))).StatusCode);
        var sent = await Client.Json(await a.Post("/_h/trades/v2/trades/send", Req([mine], [theirs])));
        var id = sent.GetProperty("tradeId").GetInt64();
        var second = (await Client.Json(await a.Post("/_h/trades/v2/trades/send", Req([mine], [theirs])))).GetProperty("tradeId").GetInt64();

        var inbound = await Client.Json(await b.Get("/_h/trades/v1/trades/Inbound?limit=10"));
        Assert.Equal(2, inbound.GetProperty("data").GetArrayLength());
        Assert.Equal(me, inbound.GetProperty("data")[0].GetProperty("user").GetProperty("id").GetInt64());
        Assert.Equal(2, (await Client.Json(await b.Get("/_h/trades/v1/trades/inbound/count"))).GetProperty("count").GetInt32());
        var detail = await Client.Json(await b.Get($"/_h/trades/v2/trades/{id}"));
        Assert.Equal("Open", detail.GetProperty("status").GetString());
        Assert.Equal(mine.ToString(), detail.GetProperty("participantAOffer").GetProperty("items")[0].GetProperty("collectibleItemInstanceId").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post($"/_h/trades/v1/trades/{id}/accept")).StatusCode); // only the recipient
        Assert.Equal(HttpStatusCode.OK, (await b.Post($"/_h/trades/v1/trades/{id}/accept")).StatusCode);
        await App.WithDb(async db =>
        {
            Assert.Equal(them, (await db.UserAssets.SingleAsync(x => x.Id == mine)).UserId);
            Assert.Equal(me, (await db.UserAssets.SingleAsync(x => x.Id == theirs)).UserId);
        });
        Assert.Equal("Completed", (await Client.Json(await a.Get($"/_h/trades/v2/trades/{id}"))).GetProperty("status").GetString());
        // the other trade offered the same copies: it can no longer complete
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Post($"/_h/trades/v1/trades/{second}/accept")).StatusCode);
        Assert.Equal("RejectedDueToError", (await Client.Json(await a.Get($"/_h/trades/v2/trades/{second}"))).GetProperty("status").GetString());
        var tradable = await Client.Json(await a.Get($"/_h/trades/v2/users/{me}/tradableItems?limit=10"));
        Assert.Equal(theirs.ToString(), tradable.GetProperty("items")[0].GetProperty("instances")[0].GetProperty("collectibleItemInstanceId").GetString());
    }
}
