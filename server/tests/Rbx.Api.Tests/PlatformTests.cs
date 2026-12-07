using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Site;

namespace Rbx.Api.Tests;

public class SiteRewriteTests
{
    [Theory]
    [InlineData("\"https://economy.roblox.com/v1/x\"", "\"/_h/economy/v1/x\"")]
    [InlineData("https:\\/\\/apis.roblox.com\\/a", "\\/_h\\/apis\\/a")]
    [InlineData("\"https://www.roblox.com/home\"", "\"/home\"")] // www is the site itself: exact Roblox paths
    [InlineData("href=\"https://www.roblox.com/catalog/95/tech-fleece\"", "href=\"/catalog/95/tech-fleece\"")]
    [InlineData("\"https://www.\".concat(l,\"/games\")", "\"\".concat(\"\",\"/games\")")]
    [InlineData("src=\"https://js.rbxcdn.com/abc.js\"", "src=\"/cdn/js/abc.js\"")]
    [InlineData("\"https://economy.\".concat(l)", "\"/_h/economy\".concat(\"\")")]
    [InlineData("\"https://apis.\".concat(l,\"/chat\")", "\"/_h/apis\".concat(\"\",\"/chat\")")]
    [InlineData("\"https://create.\".concat(r.EnvironmentUrls.domain,\"/\")", "\"/_h/create\".concat(\"\",\"/\")")]
    [InlineData("{a:\"https://abtesting.\"+(t=t.rootDomain),b:\"https://auth.\"+t,c:\"https://apis.\"+t+\"/x\"}", "{a:\"/_h/abtesting\"+(((t=t.rootDomain)),\"\"),b:\"/_h/auth\"+((t),\"\"),c:\"/_h/apis\"+((t),\"\")+\"/x\"}")]
    [InlineData("r=\"\".concat(window.location.protocol,\"//\").concat(window.location.hostname)+t", "r=\"\".concat(window.location.protocol,\"//\").concat(window.location.host)+t")]
    [InlineData("u=window.location.protocol+\"//\"+window.location.hostname", "u=window.location.protocol+\"//\"+window.location.host")]
    [InlineData("t.includes(\"roblox.com\")", "t.includes(\"roblox.com\")")] // bare domain checks are left alone
    public void Rewrites_hosts_only(string input, string expected) => Assert.Equal(expected, SiteRewrite.Text(input));
}

[Collection("db")]
public class PlatformTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Home_requires_sign_in()
    {
        var r = await App.NewClient().Get("/home");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/login?ReturnUrl=%2Fhome", r.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Currency_is_own_balance_only()
    {
        var a = App.NewClient(); var me = await a.SignUp("PlatA");
        var other = await App.NewClient().SignUp("PlatB");
        await Grant(me, 1234);
        var r = await a.Get($"/_h/economy/v1/users/{me}/currency");
        Assert.Equal(1234, (await Client.Json(r)).GetProperty("robux").GetInt64());
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Get($"/_h/economy/v1/users/{other}/currency")).StatusCode);
    }

    [Fact]
    public async Task Friends_find_profiles_and_presence()
    {
        var a = App.NewClient(); var me = await a.SignUp("PlatC");
        var b = App.NewClient(); var them = await b.SignUp("PlatD");
        await a.Post($"/v1/users/{them}/request-friendship");
        await b.Post($"/v1/users/{me}/accept-friend-request");
        await App.WithDb(db => db.Users.Where(u => u.Id == them).ExecuteUpdateAsync(s => s.SetProperty(u => u.HasVerifiedBadge, true)));

        var find = await Client.Json(await a.Get($"/_h/friends/v1/users/{me}/friends/find?userSort=1"));
        Assert.Equal(them, find.GetProperty("PageItems")[0].GetProperty("id").GetInt64());
        Assert.False(find.GetProperty("HasMore").GetBoolean());
        Assert.Equal(1, (await Client.Json(await a.Get($"/_h/friends/v1/users/{me}/friends/count"))).GetProperty("count").GetInt32());

        var prof = await Client.Json(await a.Post("/_h/apis/user-profile-api/v1/user/profiles/get-profiles", new { userIds = new[] { them }, fields = new[] { "names.username" } }));
        var d = prof.GetProperty("profileDetails")[0];
        Assert.Equal("PlatD", d.GetProperty("names").GetProperty("username").GetString());
        Assert.True(d.GetProperty("isVerified").GetBoolean());

        var pres = await Client.Json(await a.Post("/_h/presence/v1/presence/users", new { userIds = new[] { them } }));
        Assert.Equal(1, pres.GetProperty("userPresences")[0].GetProperty("userPresenceType").GetInt32()); // signed in just now: online
    }

    [Fact]
    public async Task Omni_feed_keeps_pascal_case_metadata_and_is_empty()
    {
        var a = App.NewClient(); await a.SignUp("PlatE");
        var j = await Client.Json(await a.Post("/_h/apis/discovery-api/omni-recommendation", new { pageType = "Home" }));
        Assert.Equal(0, j.GetProperty("sorts").GetArrayLength());
        Assert.True(j.GetProperty("contentMetadata").TryGetProperty("Game", out _));
    }

    [Fact]
    public async Task Experiment_values_echo_requested_layers()
    {
        var a = App.NewClient(); await a.SignUp("PlatF");
        var j = await Client.Json(await a.Post("/_h/apis/product-experimentation-platform/v1/projects/1/values", new { layers = new Dictionary<string, object> { ["Social.Friends"] = new { } } }, csrf: false));
        Assert.True(j.GetProperty("layers").GetProperty("Social.Friends").TryGetProperty("parameters", out _));
    }

    [Fact]
    public async Task Unknown_platform_calls_are_404()
    {
        var a = App.NewClient(); await a.SignUp("PlatG");
        Assert.Equal(HttpStatusCode.NotFound, (await a.Get("/_h/apis/does-not-exist/v1/x")).StatusCode);
    }
}

[Collection("db")]
public class ExperienceFeedTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Feed_lists_public_experiences_with_votes_and_hides_private_ones()
    {
        var a = App.NewClient(); var me = await a.SignUp("FeedA");
        await App.WithDb(async db =>
        {
            await OperatorCommands.ImportExperiencesAsync(db, [new("Public One", "d", "User", me), new("Hidden One", "d", "User", me, IsPublic: false)], RowSource.DevFixture);
            var pub = await db.Experiences.SingleAsync(e => e.Name == "Public One");
            pub.Visits = 5;
            db.ExperienceVotes.Add(new ExperienceVote { ExperienceId = pub.Id, UserId = me, Up = true });
            await db.SaveChangesAsync();
        });
        var j = await Client.Json(await a.Post("/_h/apis/discovery-api/omni-recommendation", new { pageType = "Home" }));
        var sort = j.GetProperty("sorts")[0];
        Assert.Equal("Recommended For You", sort.GetProperty("topic").GetString());
        Assert.Equal(1, sort.GetProperty("recommendationList").GetArrayLength());
        var id = sort.GetProperty("recommendationList")[0].GetProperty("contentId").GetInt64();
        var game = j.GetProperty("contentMetadata").GetProperty("Game").GetProperty(id.ToString());
        Assert.Equal("Public One", game.GetProperty("name").GetString());
        Assert.Equal(1, game.GetProperty("totalUpVotes").GetInt32());
        Assert.True(game.GetProperty("rootPlaceId").GetInt64() >= 1000000);
    }

    [Fact]
    public async Task Continue_sort_shows_only_the_callers_own_recent_public_plays()
    {
        var a = App.NewClient(); var me = await a.SignUp("PlayA");
        var other = await App.NewClient().SignUp("PlayB");
        await App.WithDb(async db =>
        {
            await OperatorCommands.ImportExperiencesAsync(db, [new("Older", "d", "User", me), new("Newer", "d", "User", me), new("Theirs", "d", "User", me), new("Hidden", "d", "User", me, IsPublic: false)], RowSource.DevFixture);
            long Id(string n) => db.Experiences.Single(e => e.Name == n).Id;
            db.ExperiencePlays.AddRange(
                new ExperiencePlay { UserId = me, ExperienceId = Id("Older"), LastPlayedAt = DateTime.UtcNow.AddDays(-2) },
                new ExperiencePlay { UserId = me, ExperienceId = Id("Newer"), LastPlayedAt = DateTime.UtcNow.AddHours(-1) },
                new ExperiencePlay { UserId = me, ExperienceId = Id("Hidden"), LastPlayedAt = DateTime.UtcNow },
                new ExperiencePlay { UserId = other, ExperienceId = Id("Theirs"), LastPlayedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        });
        var j = await Client.Json(await a.Post("/_h/apis/discovery-api/omni-recommendation", new { pageType = "Home" }));
        var sorts = j.GetProperty("sorts");
        Assert.Equal("Continue", sorts[0].GetProperty("topic").GetString());
        var names = sorts[0].GetProperty("recommendationList").EnumerateArray()
            .Select(x => j.GetProperty("contentMetadata").GetProperty("Game").GetProperty(x.GetProperty("contentId").GetInt64().ToString()).GetProperty("name").GetString()).ToList();
        Assert.Equal(["Newer", "Older"], names);
    }

    [Fact]
    public async Task Import_rejects_unknown_creator_atomically()
    {
        await App.WithDb(async db =>
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => OperatorCommands.ImportExperiencesAsync(db, [new("Ok", "d", "User", 999999)], RowSource.DevFixture));
            Assert.Equal(0, await db.Experiences.CountAsync());
        });
    }

    [Fact]
    public async Task Platform_config_drives_behaviors_and_experiments()
    {
        var a = App.NewClient(); await a.SignUp("FeedB");
        var b = await Client.Json(await a.Get("/_h/apis/universal-app-configuration/v1/behaviors/web-rename-friends/content"));
        Assert.False(b.GetProperty("renameFriendsToConnections").GetBoolean());
        var x = await Client.Json(await a.Post("/_h/apis/product-experimentation-platform/v1/projects/1/values", new { layers = new Dictionary<string, object> { ["Social.Friends"] = new { } } }, csrf: false));
        Assert.True(x.GetProperty("layers").GetProperty("Social.Friends").GetProperty("parameters").GetProperty("enableAddFriendsTileOnWeb").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await a.Get("/_h/apis/universal-app-configuration/v1/behaviors/not-a-behavior/content")).StatusCode);
    }
}
