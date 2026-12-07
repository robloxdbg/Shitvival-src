using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class AccountSettingsTests(TestApp app) : CommerceBase(app)
{
    const string Password = "correct-horse-1";

    [Fact]
    public async Task Account_changes_need_the_password_and_persist()
    {
        var a = App.NewClient(); var id = await a.SignUp("Changer");
        var other = App.NewClient();
        await other.Post("/_h/auth/v2/login", new { ctype = "Username", cvalue = "Changer", password = Password });

        Assert.Equal(HttpStatusCode.Forbidden, (await a.Post("/_h/accountsettings/v1/email", new { emailAddress = "me@example.com", password = "wrong-password" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post("/_h/accountsettings/v1/email", new { emailAddress = "nope", password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/_h/accountsettings/v1/email", new { emailAddress = "me@example.com", password = Password })).StatusCode);
        Assert.Equal("m*@example.com", (await Client.Json(await a.Get("/_h/accountsettings/v1/email"))).GetProperty("emailAddress").GetString());

        Assert.Equal(HttpStatusCode.OK, (await a.Post("/_h/users/v1/gender", new { gender = 3 })).StatusCode);
        Assert.Equal(3, (await Client.Json(await a.Get("/_h/users/v1/gender"))).GetProperty("gender").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await a.Send(HttpMethod.Patch, $"/_h/users/v1/users/{id}/display-names", new { newDisplayName = "Shown Name" })).StatusCode);

        var sessions = (await Client.Json(await a.Get("/_h/apis/token-metadata-service/v1/sessions"))).GetProperty("sessions");
        Assert.Equal(2, sessions.GetArrayLength());

        // a new password signs the other device out and replaces the old one
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/_h/auth/v2/user/passwords/change", new { currentPassword = Password, newPassword = "battery-staple-2" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.Get("/_h/users/v1/gender")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Post("/_h/auth/v2/username", new { username = "Changed", password = Password })).StatusCode);

        // a username costs Robux
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post("/_h/auth/v2/username", new { username = "Changed", password = "battery-staple-2" })).StatusCode);
        await App.WithDb(async db => await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, 1500L)));
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/_h/auth/v2/username", new { username = "Changed", password = "battery-staple-2" })).StatusCode);
        await App.WithDb(async db =>
        {
            var u = await db.Users.SingleAsync(x => x.Id == id);
            Assert.Equal(("Changed", "Shown Name", 500L), (u.Username, u.DisplayName, u.Robux));
        });
    }

    [Fact]
    public async Task The_settings_page_and_app_find_what_they_ask_for()
    {
        var a = App.NewClient(); var id = await a.SignUp("AppUser");
        Assert.Equal(HttpStatusCode.OK, (await a.Get($"/_h/users/v1/users/{id}/display-names/validate?displayName=New%20Name")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Get($"/_h/users/v1/users/{id}/display-names/validate?displayName=d")).StatusCode);
        Assert.True((await Client.Json(await a.Get("/_h/apis/guac-v2/v1/bundles/account-settings-ui"))).GetProperty("displayChangeUsername").GetBoolean());
        async Task<bool> Verified() => (await Client.Json(await a.Get("/my/settings/json"))).GetProperty("IsEmailVerified").GetBoolean();
        Assert.False(await Verified());
        await a.Post("/_h/accountsettings/v1/email", new { emailAddress = "app@example.com", password = Password });
        Assert.True(await Verified());

        // the page's own username dialog sends only the name
        await App.WithDb(async db => await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, 1000L)));
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/_h/auth/v1/username", new { username = "AppRenamed" })).StatusCode);
        Assert.Equal(0, (await Client.Json(await a.Get("/_h/economy/v1/user/currency"))).GetProperty("robux").GetInt64());

        foreach (var url in new[] { "/_h/accountinformation/v1/phone", "/_h/auth/v1/xbox/connection", "/_h/auth/v1/palisades-live/is-live",
            "/_h/apis/transfer/v1/robux-transfer/user-transfer-limit", "/_h/apis/hba-service/v1/getServerNonce", "/_h/apis/token-metadata-service/v1/sessions?desiredLimit=25", "/Upgrades/Robux.aspx" })
            Assert.Equal(HttpStatusCode.OK, (await a.Get(url)).StatusCode);
        Assert.Contains("frame-src", string.Join(" ", (await a.Get("/my/account")).Headers.GetValues("Content-Security-Policy")));
        Assert.Equal(System.Text.Json.JsonValueKind.Object, (await Client.Json(await a.Post("/_h/apis/platform-chat-api/v2/get-modal-sequence"))).GetProperty("modal_layout").ValueKind);
    }

    [Fact]
    public async Task Privacy_and_purchase_settings_change_what_others_may_do()
    {
        var a = App.NewClient(); var aid = await a.SignUp("PrivateA");
        var b = App.NewClient(); var bid = await b.SignUp("PrivateB");
        Task<HttpResponseMessage> Set(object body) => b.Post("/_h/apis/user-settings-api/v1/user-settings", body);
        async Task<HttpStatusCode> Inventory() => (await a.Get($"/_h/inventory/v1/users/{bid}/assets/collectibles")).StatusCode;
        async Task<bool> CanTrade() => (await Client.Json(await a.Get($"/_h/trades/v1/users/{bid}/can-trade-with"))).GetProperty("canTrade").GetBoolean();

        Assert.Equal(HttpStatusCode.OK, await Inventory());
        Assert.True(await CanTrade());
        await Set(new { whoCanSeeMyInventory = "Friends", whoCanTradeWithMe = "Friends" });
        Assert.Equal(HttpStatusCode.Forbidden, await Inventory());
        Assert.False(await CanTrade());

        // where someone plays is shown only to those who may join them (by default friends and those they follow)
        await b.Post("/_h/presence/v1/presence/register-app-presence", new { placeId = 1818, universeId = 1, gameId = "00000000-0000-0000-0000-000000000001" });
        async Task<System.Text.Json.JsonElement> Presence() => (await Client.Json(await a.Post("/_h/presence/v1/presence/users", new { userIds = new[] { bid } }))).GetProperty("userPresences")[0];
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await Presence()).GetProperty("placeId").ValueKind);

        await a.Post($"/v1/users/{bid}/request-friendship"); await b.Post($"/v1/users/{aid}/accept-friend-request");
        Assert.Equal(HttpStatusCode.OK, await Inventory());
        Assert.True(await CanTrade());
        Assert.Equal(1818, (await Presence()).GetProperty("placeId").GetInt64());
        await Set(new { whoCanSeeMyInventory = "NoOne" });
        Assert.Equal(HttpStatusCode.Forbidden, await Inventory());

        await Set(new { enablePurchases = "Disabled" });
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Post("/_h/auth/v2/username", new { username = "PrivateC", password = Password })).StatusCode);
    }
}
