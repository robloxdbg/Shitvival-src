using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class AvatarTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Avatar_state_has_roblox_shape_and_wearing_lists_worn_items()
    {
        var a = App.NewClient(); var me = await a.SignUp("AvatarA");
        long itemId = 0;
        await App.WithDb(async db =>
        {
            itemId = (await OperatorCommands.ImportItemsAsync(db, [new("Cap", 8, "d", "User", me, false, null)], RowSource.DevFixture), await db.CatalogItems.MaxAsync(i => i.Id)).Item2;
            await db.CatalogItems.Where(i => i.Id == itemId).ExecuteUpdateAsync(s => s.SetProperty(i => i.SourceAssetId, 607702162L));
            db.UserAvatars.Add(new UserAvatar { UserId = me, AvatarType = "R6", TorsoColorId = 23 });
            db.UserWornItems.Add(new UserWornItem { UserId = me, CatalogItemId = itemId });
            await db.SaveChangesAsync();
        });
        var av = await Client.Json(await a.Get($"/_h/avatar/v1/users/{me}/avatar"));
        Assert.Equal("R6", av.GetProperty("playerAvatarType").GetString());
        Assert.Equal(23, av.GetProperty("bodyColors").GetProperty("torsoColorId").GetInt32());
        Assert.Equal(194, av.GetProperty("bodyColors").GetProperty("headColorId").GetInt32());
        Assert.Equal(itemId, av.GetProperty("assets")[0].GetProperty("id").GetInt64());
        Assert.Equal("Hat", av.GetProperty("assets")[0].GetProperty("assetType").GetProperty("name").GetString());
        var wearing = await Client.Json(await a.Get($"/_h/avatar/v1/users/{me}/currently-wearing"));
        Assert.Equal(itemId, wearing.GetProperty("assetIds")[0].GetInt64());

        // the renderer description carries the Roblox source asset id, not the site's item id
        var desc = System.Text.Json.JsonSerializer.Serialize(Rbx.Api.Site.AvatarRender.Description(new UserAvatar { UserId = me }, [new CatalogItem { Id = itemId, AssetTypeId = 8, SourceAssetId = 607702162 }]));
        Assert.Contains("607702162", desc);
    }

    [Fact]
    public async Task Thumbnails_report_error_when_the_render_service_is_unavailable_and_files_are_hash_only()
    {
        var a = App.NewClient(); var me = await a.SignUp("AvatarB");
        var t = await Client.Json(await a.Get($"/_h/thumbnails/v1/users/avatar-3d?userId={me}"));
        Assert.Equal("Error", t.GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await a.Get("/thumbs/3d/not-a-hash")).StatusCode);
    }

    [Fact]
    public async Task Limited_kinds_map_to_roblox_item_restrictions_and_items_without_source_stay_pending()
    {
        var a = App.NewClient(); var me = await a.SignUp("LimitedA");
        long lim = 0, limU = 0, plain = 0;
        await App.WithDb(async db =>
        {
            db.CatalogItems.Add(new CatalogItem { Name = "Classic Limited", AssetTypeId = 8, CreatorType = CreatorType.User, CreatorTargetId = me, Limited = LimitedKind.Limited, SourceAssetId = 1365767 });
            db.CatalogItems.Add(new CatalogItem { Name = "Limited U", AssetTypeId = 8, CreatorType = CreatorType.User, CreatorTargetId = me, Limited = LimitedKind.LimitedUnique, TotalQuantity = 23, RemainingQuantity = 0 });
            db.CatalogItems.Add(new CatalogItem { Name = "Plain", AssetTypeId = 8, CreatorType = CreatorType.User, CreatorTargetId = me });
            await db.SaveChangesAsync();
            var ids = await db.CatalogItems.OrderByDescending(i => i.Id).Take(3).Select(i => i.Id).ToListAsync();
            (plain, limU, lim) = (ids[0], ids[1], ids[2]);
        });
        async Task<string[]> R(long id) => (await Client.Json(await a.Get($"/v1/catalog/items/{id}/details"))).GetProperty("itemRestrictions").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Equal(["Limited"], await R(lim));
        Assert.Equal(["LimitedUnique"], await R(limU));
        Assert.Empty(await R(plain));
        // thumbnails: no source asset -> Pending (never a fake image); render service unreachable in tests -> Error
        var t = await Client.Json(await a.Get($"/_h/thumbnails/v1/assets?assetIds={plain},{lim}&size=150x150"));
        Assert.Equal("Pending", t.GetProperty("data")[0].GetProperty("state").GetString());
        Assert.Equal("Error", t.GetProperty("data")[1].GetProperty("state").GetString());
        // resale data: limiteds only
        Assert.Equal(HttpStatusCode.OK, (await a.Get($"/_h/economy/v1/assets/{limU}/resale-data")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Get($"/_h/economy/v1/assets/{plain}/resale-data")).StatusCode);
    }

    [Fact]
    public async Task Games_without_images_get_robloxs_default_icon_and_thumbnail()
    {
        var a = App.NewClient(); await a.SignUp("GameImgA");
        var icons = await Client.Json(await a.Get("/_h/thumbnails/v1/games/icons?universeIds=5,6&size=512x512"));
        Assert.Equal("/thumbs/default/game-icon.png", icons.GetProperty("data")[0].GetProperty("imageUrl").GetString());
        var thumbs = await Client.Json(await a.Get("/_h/thumbnails/v1/games/multiget/thumbnails?universeIds=5&countPerUniverse=1"));
        Assert.Equal("/thumbs/default/game-thumbnail.png", thumbs.GetProperty("data")[0].GetProperty("thumbnails")[0].GetProperty("imageUrl").GetString());
        var png = await a.Get("/thumbs/default/game-icon.png");
        Assert.Equal(HttpStatusCode.OK, png.StatusCode);
        Assert.Equal("image/png", png.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Get("/thumbs/default/other.png")).StatusCode);
    }

    [Fact]
    public async Task Avatar_editor_v4_state_patch_and_inventory_use_roblox_shapes()
    {
        var a = App.NewClient(); var me = await a.SignUp("EditorA");
        long hat = 0, shirt = 0, notOwned = 0;
        await App.WithDb(async db =>
        {
            db.CatalogItems.AddRange(
                new CatalogItem { Name = "Hat", AssetTypeId = 8, CreatorType = CreatorType.User, CreatorTargetId = me },
                new CatalogItem { Name = "Shirt", AssetTypeId = 11, CreatorType = CreatorType.User, CreatorTargetId = me },
                new CatalogItem { Name = "Not owned", AssetTypeId = 8, CreatorType = CreatorType.User, CreatorTargetId = me });
            await db.SaveChangesAsync();
            var ids = await db.CatalogItems.OrderByDescending(i => i.Id).Take(3).Select(i => i.Id).ToListAsync();
            (notOwned, shirt, hat) = (ids[0], ids[1], ids[2]);
            db.UserAssets.AddRange(new UserAsset { UserId = me, CatalogItemId = hat }, new UserAsset { UserId = me, CatalogItemId = shirt });
            await db.SaveChangesAsync();
        });
        var v4 = await Client.Json(await a.Get("/_h/avatar/v4/avatar?selectionTypes=0"));
        Assert.Equal("A3A2A5", v4.GetProperty("avatarModel").GetProperty("bodyColors").GetProperty("headColor").GetString()); // 194 Medium stone grey
        Assert.Equal(0, v4.GetProperty("avatarModel").GetProperty("assets").GetArrayLength());

        var patch = new
        {
            updateTypes = new[] { "UpdateAssets", "UpdateBodyColors", "UpdateAvatarType" },
            avatarDefinition = new { updateAvatarModel = new {
                assets = new[] { new { id = hat }, new { id = shirt }, new { id = notOwned } },
                bodyColors = new { headColor = "F2F3F3", torsoColor = "#0D69AC", rightArmColor = "F2F3F3", leftArmColor = "F2F3F3", rightLegColor = "F2F3F3", leftLegColor = "F2F3F3" },
                playerAvatarType = "R6" } },
        };
        Assert.Equal(HttpStatusCode.OK, (await a.Send(new HttpMethod("PATCH"), "/_h/avatar/v4/avatar", patch)).StatusCode);
        await App.WithDb(async db =>
        {
            var worn = await db.UserWornItems.Where(w => w.UserId == me).Select(w => w.CatalogItemId).OrderBy(x => x).ToListAsync();
            Assert.Equal(new[] { hat, shirt }.OrderBy(x => x), worn); // items the user doesn't own are not worn
            var av = await db.UserAvatars.SingleAsync(x => x.UserId == me);
            Assert.Equal(("R6", 1, 23), (av.AvatarType, av.HeadColorId, av.TorsoColorId)); // hex -> BrickColor (White, Bright blue)
        });

        Assert.Equal(HttpStatusCode.OK, (await a.Post($"/_h/avatar/v1/avatar/assets/{hat}/remove")).StatusCode);
        var inv = await Client.Json(await a.Get("/_h/avatar/v1/avatar-inventory?sortOption=1&pageLimit=50&itemCategories[0].ItemType=Asset&itemCategories[0].ItemSubType=8"));
        var items = inv.GetProperty("avatarInventoryItems");
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal(hat, items[0].GetProperty("itemId").GetInt64());
        Assert.Equal(8, items[0].GetProperty("itemCategory").GetProperty("itemSubType").GetInt32());
        var outfits = await Client.Json(await a.Get("/_h/avatar/v1/avatar-inventory?sortOption=1&itemCategories[0].ItemType=Outfit&itemCategories[0].ItemSubType=1"));
        Assert.Equal(0, outfits.GetProperty("avatarInventoryItems").GetArrayLength());

        var rules = await Client.Json(await a.Get("/_h/avatar/v1/avatar-rules"));
        Assert.DoesNotContain(rules.GetProperty("wearableAssetTypes").EnumerateArray(), t => t.GetProperty("id").GetInt32() is 88 or 89 or 90); // 2026 makeup
        Assert.Equal(HttpStatusCode.Unauthorized, (await App.NewClient().Get("/_h/avatar/v4/avatar")).StatusCode);
    }

    [Fact]
    public void Core_lib_url_rules_keep_this_servers_port_path_prefix_and_scheme()
    {
        var src = "{key:\"new\",value:function(e,n){return e.port=\"\",new t(e,n)}}" +
                  "{key:\"withPath\",value:function(e){var n=eX(this.url);return n.pathname=e,new t(n,this.searchParams)}}" +
                  "eX=function(e){return eF(new URL(e))}" +
                  "if(e.password=\"\",e.username=\"\",!eI(r,e.protocol))return ey({code:\"ForbiddenScheme\"";
        var o = Rbx.Api.Site.SiteRewrite.Text(src);
        Assert.Contains("e.hostname!==window.location.hostname&&(e.port=\"\")", o);
        Assert.Contains("n.pathname=((/^\\/_h\\/[^/]+/.exec(n.pathname)||[\"\"])[0])+e,", o);
        Assert.Contains("eF(new URL(e,window.location.href))", o);
        Assert.Contains("!(e.protocol===window.location.protocol||eI(r,e.protocol)))return ey(", o);
    }

    [Fact]
    public async Task Characters_create_list_update_details_delete()
    {
        var a = App.NewClient(); var me = await a.SignUp("OutfitA");
        long hat = 0;
        await App.WithDb(async db =>
        {
            var it = new CatalogItem { Name = "Hat", AssetTypeId = 8, CreatorType = CreatorType.User, CreatorTargetId = me };
            db.CatalogItems.Add(it); await db.SaveChangesAsync(); hat = it.Id;
            db.UserAssets.Add(new UserAsset { UserId = me, CatalogItemId = hat }); await db.SaveChangesAsync();
        });
        var create = new { outfitDefinition = new { updateOutfitModel = new {
            name = "My Look", playerAvatarType = "R6", scale = new { height = 1.0, width = 1.0, head = 1.0, depth = 1.0, proportion = 0.0, bodyType = 0.0 },
            bodyColors = new { headColor = "F2F3F3", torsoColor = "0D69AC", rightArmColor = "F2F3F3", leftArmColor = "F2F3F3", rightLegColor = "F2F3F3", leftLegColor = "F2F3F3" },
            assets = new[] { new { id = hat }, new { id = 999999L } } } } };
        var made = await Client.Json(await a.Post("/_h/avatar/v4/outfits/create", create));
        var id = made.GetProperty("outfit").GetProperty("id").GetInt64();
        var inv = await Client.Json(await a.Get("/_h/avatar/v1/avatar-inventory?sortOption=1&itemCategories[0].ItemType=Outfit&itemCategories[0].ItemSubType=3"));
        var row = inv.GetProperty("avatarInventoryItems")[0];
        Assert.Equal((id, "My Look"), (row.GetProperty("itemId").GetInt64(), row.GetProperty("itemName").GetString()));
        Assert.Equal("0D69AC", row.GetProperty("outfitDetail").GetProperty("bodyColor3s").GetProperty("torsoColor3").GetString());
        Assert.Equal(1, row.GetProperty("outfitDetail").GetProperty("assets").GetArrayLength()); // unowned item dropped
        Assert.Equal(HttpStatusCode.OK, (await a.Send(new HttpMethod("PATCH"), $"/_h/avatar/v4/outfits/{id}", new { updateTypes = new[] { "UpdateName" }, outfitDefinition = new { updateOutfitModel = new { name = "Renamed" } } })).StatusCode);
        var d = await Client.Json(await a.Get($"/_h/avatar/v4/outfits/{id}/details?checkAssetAvailability=true"));
        Assert.Equal(("Renamed", "R6"), (d.GetProperty("outfitModel").GetProperty("name").GetString(), d.GetProperty("outfitModel").GetProperty("playerAvatarType").GetString()));
        Assert.Equal(HttpStatusCode.OK, (await a.Post($"/_h/avatar/v1/outfits/{id}/delete")).StatusCode);
        Assert.Equal(0, (await Client.Json(await a.Get("/_h/avatar/v1/avatar-inventory?itemCategories[0].ItemType=Outfit&itemCategories[0].ItemSubType=3"))).GetProperty("avatarInventoryItems").GetArrayLength());
    }
}
