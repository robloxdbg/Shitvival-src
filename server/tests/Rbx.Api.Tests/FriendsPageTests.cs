using System.Net;

namespace Rbx.Api.Tests;

[Collection("db")]
public class FriendsPageTests(TestApp app) : CommerceBase(app)
{
    static async Task Befriend(Client a, long aId, Client b, long bId)
    {
        await a.Post($"/v1/users/{bId}/request-friendship");
        await b.Post($"/v1/users/{aId}/accept-friend-request");
    }

    [Fact]
    public async Task Recommendations_are_friends_of_friends_ranked_by_mutuals_and_flag_incoming_requests()
    {
        var me = App.NewClient(); var iMe = await me.SignUp("RecMe");
        var f1 = App.NewClient(); var i1 = await f1.SignUp("RecF1");
        var f2 = App.NewClient(); var i2 = await f2.SignUp("RecF2");
        var x = App.NewClient(); var ix = await x.SignUp("RecX");   // friend of f1 and f2 -> 2 mutuals
        var y = App.NewClient(); var iy = await y.SignUp("RecY");   // friend of f1 only, and sent me a request
        var z = App.NewClient(); var iz = await z.SignUp("RecZ");   // friend of f2, but I already asked them -> excluded
        await Befriend(me, iMe, f1, i1); await Befriend(me, iMe, f2, i2);
        await Befriend(x, ix, f1, i1); await Befriend(x, ix, f2, i2); await Befriend(y, iy, f1, i1); await Befriend(z, iz, f2, i2);
        await y.Post($"/v1/users/{iMe}/request-friendship");
        await me.Post($"/v1/users/{iz}/request-friendship");

        var data = (await Client.Json(await me.Get($"/_h/friends/v1/users/{iMe}/friends/recommendations"))).GetProperty("data");
        Assert.Equal(["RecX", "RecY"], data.EnumerateArray().Select(d => d.GetProperty("name").GetString()).ToList());
        Assert.Equal(["RecF1", "RecF2"], data[0].GetProperty("mutualFriendsList").EnumerateArray().Select(n => n.GetString()).ToList());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, data[0].GetProperty("friendRequest").ValueKind);
        Assert.Equal(iy, data[1].GetProperty("friendRequest").GetProperty("senderId").GetInt64());
        Assert.Equal(HttpStatusCode.Forbidden, (await me.Get($"/_h/friends/v1/users/{i1}/friends/recommendations")).StatusCode);

        var reqs = await Client.Json(await me.Get("/_h/friends/v1/my/friends/requests?limit=50"));
        Assert.Equal("RecY", reqs.GetProperty("data")[0].GetProperty("name").GetString());
        Assert.Equal("RecF1", reqs.GetProperty("data")[0].GetProperty("mutualFriendsList")[0].GetString());
        Assert.Equal(HttpStatusCode.OK, (await me.Post("/_h/friends/v1/user/friend-requests/decline-all")).StatusCode);
        Assert.Equal(0, (await Client.Json(await me.Get("/_h/friends/v1/my/friends/requests"))).GetProperty("data").GetArrayLength());
    }

    [Fact]
    public async Task Followers_and_followings_page_with_offset_cursors_and_metadata_names_the_target()
    {
        var star = App.NewClient(); var iStar = await star.SignUp("Star");
        for (var n = 0; n < 3; n++) { var f = App.NewClient(); await f.SignUp($"Fan{n}"); await f.Post($"/v1/users/{iStar}/follow"); }
        var p1 = await Client.Json(await star.Get($"/_h/friends/v1/users/{iStar}/followers?limit=2&sortOrder=Desc"));
        Assert.Equal(["Fan2", "Fan1"], p1.GetProperty("data").EnumerateArray().Select(d => d.GetProperty("name").GetString()).ToList());
        var p2 = await Client.Json(await star.Get($"/_h/friends/v1/users/{iStar}/followers?limit=2&cursor={p1.GetProperty("nextPageCursor").GetString()}"));
        Assert.Equal("Fan0", p2.GetProperty("data")[0].GetProperty("name").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, p2.GetProperty("nextPageCursor").ValueKind);
        Assert.Equal(0, (await Client.Json(await star.Get($"/_h/friends/v1/users/{iStar}/followings"))).GetProperty("data").GetArrayLength());

        var meta = await Client.Json(await star.Get($"/_h/friends/v1/metadata?targetUserId={iStar}"));
        Assert.Equal("Star", meta.GetProperty("userName").GetString());
    }

    [Fact]
    public async Task Someone_with_no_friends_is_offered_random_users_but_not_banned_ones()
    {
        var lonely = App.NewClient(); var me = await lonely.SignUp("Lonely");
        var a = App.NewClient(); var ia = await a.SignUp("RandA");
        var b = App.NewClient(); var ib = await b.SignUp("RandB");
        await App.WithDb(async db =>
        {
            db.ModerationActions.Add(new Rbx.Api.Data.ModerationAction { UserId = ib, Kind = Rbx.Api.Data.ModerationKind.Ban, Reason = "test" });
            await db.SaveChangesAsync();
        });
        var data = (await Client.Json(await lonely.Get($"/_h/friends/v1/users/{me}/friends/recommendations"))).GetProperty("data");
        var ids = data.EnumerateArray().Select(d => d.GetProperty("id").GetInt64()).ToList();
        Assert.Contains(ia, ids);
        Assert.DoesNotContain(ib, ids); // banned
        Assert.DoesNotContain(me, ids);
        Assert.All(data.EnumerateArray(), d => Assert.Equal(0, d.GetProperty("mutualFriendsList").GetArrayLength()));
    }
}
