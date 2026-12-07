using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class CommunityConfigurationTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Owners_edit_roles_and_assign_members_without_cross_community_access()
    {
        var owner = App.NewClient();
        var ownerId = await owner.SignUp("RoleOwner");
        var member = App.NewClient();
        var memberId = await member.SignUp("RoleMember");
        long id = 0;
        await App.WithDb(async db =>
        {
            var group = await Groups(db, ownerId);
            id = group.Id;
            var role = new GroupRole { GroupId = id, Name = "Member", Rank = 1 };
            db.GroupRoles.Add(role);
            await db.SaveChangesAsync();
            db.GroupMembers.Add(new GroupMember { GroupId = id, UserId = memberId, RoleId = role.Id });
            await db.SaveChangesAsync();
        });
        var root = $"/_h/groups/v1/groups/{id}";
        var link = await owner.Post(root + "/social-links", new { type = "Twitter", title = "Community news", url = "https://x.com/example" });
        Assert.Equal(HttpStatusCode.OK, link.StatusCode);
        var linkId = (await Client.Json(link)).GetProperty("id").GetInt64();
        var links = await Client.Json(await owner.Get(root + "/social-links"));
        Assert.Equal("Community news", links.GetProperty("data")[0].GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Delete(root + $"/social-links/{linkId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.Delete(root + $"/social-links/{linkId}")).StatusCode);
        Assert.Equal(2, (await Client.Json(await owner.Get(root + "/audit-log"))).GetProperty("data").GetArrayLength());
        var created = await owner.Post(root + "/rolesets/create", new { name = "Helper", description = "Helps members", rank = 20 });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var roleId = (await Client.Json(created)).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Forbidden, (await member.Post(root + "/rolesets/create", new { name = "Escalate", rank = 254 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Post(root + "/rolesets/create", new { name = "Duplicate", rank = 20 })).StatusCode);
        var changed = await owner.Send(HttpMethod.Patch, root + $"/rolesets/{roleId}", new { name = "Support", description = "Updated description", rank = 21 });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.Send(HttpMethod.Patch, root + $"/users/{memberId}", new { roleId })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Delete(root + $"/rolesets/{roleId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.Send(HttpMethod.Patch, root + $"/roles/{roleId}/permissions", new
        {
            groupPostsPermissions = new { postToWall = true, deleteFromWall = true },
        })).StatusCode);
        await App.WithDb(async db =>
        {
            var saved = await db.GroupRoles.FindAsync(roleId);
            Assert.Equal("Updated description", saved!.Description);
            Assert.True(saved.CanDeleteWall);
        });
    }

    static async Task<Group> Groups(AppDb db, long ownerId)
    {
        var group = new Group { OwnerId = ownerId, Name = "Role test community", JoinMode = JoinMode.Anyone };
        db.Groups.Add(group);
        await db.SaveChangesAsync();
        return group;
    }
}
