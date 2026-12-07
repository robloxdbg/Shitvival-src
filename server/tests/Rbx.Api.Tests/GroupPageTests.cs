using System.Net;
using Microsoft.EntityFrameworkCore;

namespace Rbx.Api.Tests;

[Collection("db")]
public class GroupPageTests(TestApp app) : CommerceBase(app)
{
    const string G = "/_h/groups";

    async Task<(Client Owner, long OwnerId, long GroupId)> NewGroup(string owner, bool publicGroup = true)
    {
        var c = App.NewClient(); var id = await c.SignUp(owner);
        await App.WithDb(async db => { await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, 1000)); });
        var r = await c.Post("/v1/groups/create", new { name = owner + " Group", description = "d", publicGroup });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (c, id, (await Client.Json(r)).GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task Shout_wall_join_primary_and_leave_use_role_permissions()
    {
        var (o, oid, gid) = await NewGroup("GpOwner");
        Assert.Equal(HttpStatusCode.OK, (await o.Send(HttpMethod.Patch, $"{G}/v1/groups/{gid}/status", new { message = "Hello members" })).StatusCode);
        var g = await Client.Json(await o.Get($"{G}/v1/groups/{gid}"));
        Assert.Equal("Hello members", g.GetProperty("shout").GetProperty("body").GetString());
        Assert.Equal(oid, g.GetProperty("owner").GetProperty("userId").GetInt64());
        Assert.True((await Client.Json(await o.Get($"{G}/v1/groups/{gid}/membership"))).GetProperty("permissions").GetProperty("groupPostsPermissions").GetProperty("postToStatus").GetBoolean());

        var m = App.NewClient(); var mid = await m.SignUp("GpMember");
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Post($"{G}/v1/groups/{gid}/wall/posts", new { body = "not yet" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await m.Post($"{G}/v1/groups/{gid}/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Send(HttpMethod.Patch, $"{G}/v1/groups/{gid}/status", new { message = "x" })).StatusCode);
        var post = await Client.Json(await m.Post($"{G}/v1/groups/{gid}/wall/posts", new { body = "hi" }));
        var wall = await Client.Json(await m.Get($"{G}/v2/groups/{gid}/wall/posts"));
        Assert.Equal("Member", wall.GetProperty("data")[0].GetProperty("poster").GetProperty("role").GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.OK, (await o.Delete($"{G}/v1/groups/{gid}/wall/posts/{post.GetProperty("id").GetInt64()}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await m.Post($"{G}/v1/user/groups/primary", new { groupId = gid })).StatusCode);
        Assert.Equal(gid, (await Client.Json(await m.Get($"{G}/v1/users/{mid}/groups/primary/role"))).GetProperty("group").GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await m.Delete($"{G}/v1/groups/{gid}/users/{mid}")).StatusCode);
        Assert.Equal("null", await (await m.Get($"{G}/v1/users/{mid}/groups/primary/role")).Content.ReadAsStringAsync()); // leaving clears it
        Assert.Equal(HttpStatusCode.Forbidden, (await o.Delete($"{G}/v1/groups/{gid}/users/{oid}")).StatusCode); // the owner cannot leave
    }

    [Fact]
    public async Task Manual_groups_queue_requests_and_owner_only_sees_funds_and_payouts()
    {
        var (o, _, gid) = await NewGroup("GpManual", publicGroup: false);
        var m = App.NewClient(); await m.SignUp("GpAsker");
        await m.Post($"{G}/v1/groups/{gid}/users");
        Assert.True((await Client.Json(await m.Get($"{G}/v1/groups/{gid}/membership"))).GetProperty("isPendingJoin").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await m.Get($"{G}/v1/groups/{gid}/payouts")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await o.Get($"/_h/economy/v1/groups/{gid}/currency")).StatusCode);
        Assert.True((await Client.Json(await o.Get("/_h/apis/ads-management-api/v1/metadata"))).GetProperty("isAdvertiseGroupDisabled").GetBoolean());
    }
}
