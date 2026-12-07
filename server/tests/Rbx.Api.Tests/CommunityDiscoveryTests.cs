using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
namespace Rbx.Api.Tests;

[Collection("db")]
public class CommunityDiscoveryTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Discovery_lists_site_groups_and_sidebar_prefers_an_existing_primary_membership()
    {
        var c=App.NewClient(); var id=await c.SignUp("DiscoveryMember");
        long first=0,primary=0;
        await App.WithDb(async db => {
            var a=new Group {Name="First local community",OwnerId=id};var b=new Group {Name="Primary local community",OwnerId=id};
            db.Groups.AddRange(a,b);await db.SaveChangesAsync();first=a.Id;primary=b.Id;
            var roleA=new GroupRole {GroupId=a.Id,Name="Owner",Rank=255};var roleB=new GroupRole {GroupId=b.Id,Name="Owner",Rank=255};
            db.GroupRoles.AddRange(roleA,roleB);await db.SaveChangesAsync();
            db.GroupMembers.AddRange(new GroupMember {GroupId=a.Id,UserId=id,RoleId=roleA.Id,JoinedAt=DateTime.UtcNow.AddDays(-2)},new GroupMember {GroupId=b.Id,UserId=id,RoleId=roleB.Id});await db.SaveChangesAsync();
            await db.Users.Where(u=>u.Id==id).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.PrimaryGroupId,primary));
        });
        var memberships=await Client.Json(await c.Get($"/_h/groups/v1/users/{id}/groups/roles"));
        Assert.All(memberships.GetProperty("data").EnumerateArray(), row => {
            Assert.True(row.GetProperty("group").GetProperty("hasSocialModules").GetBoolean());
            Assert.Equal(1,row.GetProperty("group").GetProperty("memberCount").GetInt32());
        });
        var metadata=await Client.Json(await c.Get("/_h/groups/v1/groups/search/metadata"));
        var keyword=metadata.GetProperty("SuggestedGroupKeywords")[0].GetString();
        var groups=await Client.Json(await c.Get("/_h/groups/v1/groups/search?keyword="+Uri.EscapeDataString(keyword!)));
        Assert.Equal(2,groups.GetProperty("data").GetArrayLength());
        Assert.Equal($"/communities/{primary}/Primary-local-community",(await c.Get("/communities")).Headers.Location?.OriginalString);
        await App.WithDb(db=>db.Users.Where(u=>u.Id==id).ExecuteUpdateAsync(s=>s.SetProperty(u=>u.PrimaryGroupId,(long?)null)));
        Assert.Equal($"/communities/{first}/First-local-community",(await c.Get("/my/groups")).Headers.Location?.OriginalString);
        var visitor=App.NewClient();await visitor.SignUp("DiscoveryVisitor");
        Assert.Equal(HttpStatusCode.OK,(await visitor.Get("/communities")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await c.Get("/search/communities")).StatusCode);
    }
}
