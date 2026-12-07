using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class MarketplaceTests(TestApp app) : CommerceBase(app)
{
    static List<long> Ids(System.Text.Json.JsonElement j) => j.GetProperty("data").EnumerateArray().Select(d => d.GetProperty("id").GetInt64()).ToList();

    [Fact]
    public async Task Search_filters_by_archived_categories_limited_creator_price_and_sorts()
    {
        var c = App.NewClient(); var me = await c.SignUp("ShopCreator");
        long hat = 0, shirt = 0, limited = 0;
        await App.WithDb(async db =>
        {
            await OperatorCommands.ImportItemsAsync(db, [
                new("Shop Hat", 8, "d", "User", me, true, 50),
                new("Shop Shirt", 11, "d", "User", me, true, 5),
                new("Shop Limited", 8, "d", "User", me, true, 200, TotalQuantity: 3),
            ], RowSource.DevFixture);
            hat = await db.CatalogItems.Where(i => i.Name == "Shop Hat").Select(i => i.Id).FirstAsync();
            shirt = await db.CatalogItems.Where(i => i.Name == "Shop Shirt").Select(i => i.Id).FirstAsync();
            limited = await db.CatalogItems.Where(i => i.Name == "Shop Limited").Select(i => i.Id).FirstAsync();
        });
        const string S = "/_h/catalog/v1/search/items";
        Assert.Equal([shirt], Ids(await Client.Json(await c.Get($"{S}?category=Clothing"))));
        Assert.Equal(new[] { limited, hat }.OrderBy(x => x), Ids(await Client.Json(await c.Get($"{S}?category=Accessories"))).OrderBy(x => x));
        Assert.Equal([limited], Ids(await Client.Json(await c.Get($"{S}?category=All&salesTypeFilter=2"))));
        Assert.Equal([hat], Ids(await Client.Json(await c.Get($"{S}?minPrice=10&maxPrice=100"))));
        Assert.Equal([shirt, hat, limited], Ids(await Client.Json(await c.Get($"{S}?sortType=4&creatorName=ShopCreator"))));
        Assert.Empty(Ids(await Client.Json(await c.Get($"{S}?creatorName=Nobody"))));

        var other = App.NewClient(); var oid = await other.SignUp("ShopFan");
        Assert.Equal("null", await (await other.Get($"/_h/catalog/v1/favorites/users/{oid}/assets/{hat}/favorite")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await other.Post($"/_h/catalog/v1/favorites/users/{oid}/assets/{hat}/favorite")).StatusCode);
        Assert.Equal(1, (await Client.Json(await other.Get($"/_h/catalog/v1/favorites/assets/{hat}/count"))).GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await other.Post($"/_h/catalog/v1/favorites/users/{me}/assets/{hat}/favorite")).StatusCode);
        Assert.Equal([hat, limited], (await Client.Json(await c.Get($"/_h/catalog/v2/recommendations/assets?assetId=0&assetTypeId=8"))).GetProperty("data").EnumerateArray().Select(x => x.GetInt64()).ToList());

        var page = await c.Get($"/catalog/{hat}");
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Equal($"/catalog/{hat}/Shop-Hat", page.Headers.Location!.OriginalString);
    }
}
