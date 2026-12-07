using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class ProfileExtrasTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Roblox_badges_follow_the_official_rules_with_official_text()
    {
        var a = App.NewClient(); var me = await a.SignUp("BadgeA");
        Assert.Equal(0, (await Client.Json(await a.Get($"/v1/users/{me}/roblox-badges"))).GetArrayLength());

        await App.WithDb(async db =>
        {
            await OperatorCommands.ImportExperiencesAsync(db, [new("Popular", "d", "User", me)], RowSource.DevFixture);
            await db.Experiences.Where(e => e.CreatorTargetId == me).ExecuteUpdateAsync(s => s.SetProperty(e => e.Visits, 150));
            await db.Users.Where(u => u.Id == me).ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAt, DateTime.UtcNow.AddYears(-2)));
        });
        var badges = await Client.Json(await a.Get($"/v1/users/{me}/roblox-badges"));
        var names = badges.EnumerateArray().Select(b => b.GetProperty("name").GetString()).ToList();
        Assert.Equal(["Homestead", "Veteran"], names); // 150 visits: Homestead but not Bricksmith; 2-year-old account: Veteran
        Assert.StartsWith("The homestead badge is earned", badges[0].GetProperty("description").GetString());
    }

    [Fact]
    public async Task Profile_page_is_the_2026_capture_for_the_viewed_user_and_connections_are_not_hidden()
    {
        var a = App.NewClient(); var me = await a.SignUp("CarouselA");
        var b = App.NewClient(); var other = await b.SignUp("CarouselB");
        var html = await (await a.Get($"/users/{other}/profile")).Content.ReadAsStringAsync();
        Assert.Contains($"data-profile-id=\"{other}\"", html);          // the viewed user
        Assert.Matches($"data-userid=\"{me}\"\\s+data-name=\"CarouselA\"", html); // the viewer (user-data meta)
        Assert.Contains("<title>CarouselB - Roblox</title>", html);
        Assert.DoesNotContain("[[RBX:", html);
        Assert.DoesNotContain("/_h/www/", html);
        var access = await Client.Json(await a.Get($"/_h/apis/access-management/v1/upsell-feature-access?featureName=MustHideConnections"));
        Assert.Equal("Denied", access.GetProperty("access").GetString());
        Assert.Equal("Denied", (await Client.Json(await a.Get("/_h/apis/access-management/v1/upsell-feature-access?featureName=Other"))).GetProperty("access").GetString());
        Assert.Equal("Actionable", (await Client.Json(await a.Get("/_h/apis/access-management/v1/upsell-feature-access?featureName=IsRobloxPlusSubscribed"))).GetProperty("access").GetString());
    }

    [Fact]
    public async Task Social_links_are_validated_and_replaceable()
    {
        var a = App.NewClient(); var me = await a.SignUp("SocialA");
        var bad = await a.Post("/v1/promotion-channels", new { facebook = "https://evil.example/roblox" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post("/v1/promotion-channels", new { twitter = "http://twitter.com/x" })).StatusCode); // https only

        var ok = await Client.Json(await a.Post("/v1/promotion-channels", new { youTube = "https://www.youtube.com/roblox", twitch = "https://www.twitch.tv/roblox" }));
        Assert.Equal("https://www.youtube.com/roblox", ok.GetProperty("youtube").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, ok.GetProperty("facebook").ValueKind);

        await a.Post("/v1/promotion-channels", new { twitch = "https://www.twitch.tv/other" });
        var now = await Client.Json(await App.NewClient().Get($"/v1/users/{me}/promotion-channels"));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, now.GetProperty("youtube").ValueKind);
        Assert.Equal("https://www.twitch.tv/other", now.GetProperty("twitch").GetString());
    }

    [Fact]
    public async Task Aliases_are_private_friend_only_moderated_and_clearable()
    {
        var a = App.NewClient(); var ia = await a.SignUp("AliasA");
        var b = App.NewClient(); var ib = await b.SignUp("AliasB");
        const string Tag = "/_h/contacts/v1/user/tag", Get = "/_h/contacts/v1/user/get-tags";

        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post(Tag, new { targetUserId = ib, userTag = "Bestie" })).StatusCode); // not friends yet
        await a.Post($"/v1/users/{ib}/request-friendship");
        await b.Post($"/v1/users/{ia}/accept-friend-request");

        Assert.Equal("Moderated", (await Client.Json(await a.Post(Tag, new { targetUserId = ib, userTag = "exampleblockedterm" }))).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post(Tag, new { targetUserId = ib, userTag = new string('x', 21) })).StatusCode);
        Assert.Equal("Success", (await Client.Json(await a.Post(Tag, new { targetUserId = ib, userTag = "Bestie" }))).GetProperty("status").GetString());

        var tags = await Client.Json(await a.Post(Get, new { targetUserIds = new[] { ib } }));
        Assert.Equal(ib, tags[0].GetProperty("targetUserId").GetInt64());
        Assert.Equal("Bestie", tags[0].GetProperty("targetUserTag").GetString());
        Assert.Equal(0, (await Client.Json(await b.Post(Get, new { targetUserIds = new[] { ib } }))).GetArrayLength()); // A's alias is A's alone

        var prof = await Client.Json(await a.Post("/_h/apis/user-profile-api/v1/user/profiles/get-profiles", new { userIds = new[] { ib }, fields = new[] { "names.alias" } }));
        Assert.Equal("Bestie", prof.GetProperty("profileDetails")[0].GetProperty("names").GetProperty("alias").GetString());
        var other = await Client.Json(await b.Post("/_h/apis/user-profile-api/v1/user/profiles/get-profiles", new { userIds = new[] { ib }, fields = new[] { "names.alias" } }));
        Assert.Equal("", other.GetProperty("profileDetails")[0].GetProperty("names").GetProperty("alias").GetString());

        Assert.Equal("Success", (await Client.Json(await a.Post(Tag, new { targetUserId = ib, userTag = "" }))).GetProperty("status").GetString());
        Assert.Equal(0, (await Client.Json(await a.Post(Get, new { targetUserIds = new[] { ib } }))).GetArrayLength());
    }
}
