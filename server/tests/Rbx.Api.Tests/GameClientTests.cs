using System.Net;

namespace Rbx.Api.Tests;

[Collection("db")]
public class GameClientTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Signed_in_client_startup_reports_need_no_csrf_token()
    {
        var c = App.NewClient(); await c.SignUp("ClientBoot");
        var r = await c.Post("/_h/apis/browser-tracker-api/device/initialize", csrf: false);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Game_server_reads_a_players_avatar_without_a_session()
    {
        var id = await App.NewClient().SignUp("AvatarOwner");
        var server = App.NewClient();
        var avatar = await Client.Json(await server.Get($"/_h/avatar/v2/avatar/avatar?userId={id}"));
        Assert.Equal("R15", avatar.GetProperty("resolvedAvatarType").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await server.Get("/_h/avatar/v2/avatar/avatar?userId=999999")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.Get("/_h/avatar/v2/avatar/avatar")).StatusCode);
    }

    [Fact]
    public async Task Desktop_app_startup_calls_answer()
    {
        var c = App.NewClient(); var id = await c.SignUp("DesktopBoot");
        var agreements = await Client.Json(await c.Get("/_h/apis/user-agreements/v1/agreements-resolution/Web"));
        Assert.Equal(System.Text.Json.JsonValueKind.Array, agreements.ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/_h/apis/validate-machine", csrf: false)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Get("/_h/apis//robuxbadge/v1/robuxbadge")).StatusCode);
        Assert.Equal("Light", (await Client.Json(await c.Get($"/_h/accountsettings/v1/themes/User/{id}"))).GetProperty("themeType").GetString());
        Assert.Equal(HttpStatusCode.OK, (await c.Get("/_h/clientsettingscdn/v2/client-version/MacPlayer")).StatusCode);
    }

    [Fact]
    public async Task Game_client_policy_and_unknown_assets()
    {
        var c = App.NewClient(); await c.SignUp("PolicyReader");
        var policy = await Client.Json(await c.Get("/_h/apis/player-policy-service/v1/player-policy-client"));
        Assert.False(policy.GetProperty("arePaidRandomItemsRestricted").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get("/_h/economy/v2/assets/999999999/details")).StatusCode);
        var batch = await Client.Json(await c.Post("/_h/assetdelivery/v1/assets/batch", new[] { new { requestId = "a", assetId = 1 } }, csrf: false));
        Assert.Equal(404, batch[0].GetProperty("errors")[0].GetProperty("code").GetInt32()); // the Roblox fallback is off in tests
    }

    [Fact]
    public async Task In_experience_lookups_answer_without_a_csrf_token()
    {
        var c = App.NewClient(); await c.SignUp("PassHolder");
        var owned = await Client.Json(await c.Post("/_h/apis/game-passes/v1/game-passes:batchGetOwnership", csrf: false));
        Assert.Equal(0, owned.GetProperty("ownershipIdentifiers").GetArrayLength());
        var allowed = await Client.Json(await c.Post("/_h/apis/asset-permissions-api/v1/assets/check-permissions", new { requests = new[] { new { } } }, csrf: false));
        Assert.Equal("HasPermission", allowed.GetProperty("results")[0].GetProperty("value").GetProperty("status").GetString());
        var home = await Client.Json(await c.Post("/_h/apis/discovery-api/omni-recommendation"));
        Assert.Equal("Home", home.GetProperty("pageType").GetString());
    }

    [Fact]
    public async Task Desktop_app_marketplace_and_avatar_lookups()
    {
        var c = App.NewClient(); var id = await c.SignUp("Shopper");
        Assert.Equal(HttpStatusCode.OK, (await c.Get("/_h/catalog/v2/search/items/details?sortType=Relevance&limit=120&keyword=")).StatusCode);
        Assert.Equal("R15", (await Client.Json(await c.Get($"/_h/avatar/v2/avatar/avatar-fetch/?placeId=0&userId={id}"))).GetProperty("resolvedAvatarType").GetString());
        Assert.Equal(HttpStatusCode.OK, (await c.Get($"/_h/avatar/v2/avatar/users/{id}/avatar")).StatusCode);
        Assert.Equal(0, (await Client.Json(await c.Get($"/_h/avatar/v2/avatar/users/{id}/outfits"))).GetProperty("data").GetArrayLength());
    }

    [Fact]
    public async Task Desktop_app_profile_lookup_uses_capitalised_keys()
    {
        var c = App.NewClient(); var id = await c.SignUp("NamedFriend");
        var r = await Client.Json(await c.Post("/_h/apis/user-profile-api/v1/user/profiles/get-profiles", new Dictionary<string, object> { ["UserIds"] = new[] { id.ToString() } }));
        Assert.Equal("NamedFriend", r.GetProperty("profileDetails")[0].GetProperty("names").GetProperty("username").GetString());
    }

    [Fact]
    public async Task Game_page_extras_answer()
    {
        var c = App.NewClient();
        foreach (var url in new[] { "/_h/games/v1/private-servers/enabled-in-universe/1", "/_h/games/v1/games/1/votes", "/_h/voice/v1/settings", "/_h/apis/game-passes/v1/universes/1/game-passes" })
            Assert.Equal(HttpStatusCode.OK, (await c.Get(url)).StatusCode);
    }
}
