using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
public class ProfileHeaderApiController(AppDb db) : ControllerBase
{
    
    [HttpGet("/_h/friends/v1/metadata")]
    public async Task<object> FriendsMetadata([FromQuery] long targetUserId)
    {
        HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().Where(x => x.Id == targetUserId).Select(x => new { x.Username, x.DisplayName }).FirstOrDefaultAsync()
            ?? throw ApiException.BadRequest(1, "The target user is invalid or does not exist.");
        return new
        {
            isFriendsFilterBarEnabled = false, isFriendsPageSortExperimentEnabled = false, isFriendsUserDataStoreCacheEnabled = false,
            frontendFriendsUserDataStoreCacheTTLInMS = 0, isSortFriendsInApiExperimentEnabled = false,
            userName = u.Username, displayName = u.DisplayName,
        };
    }

    [HttpGet("/_h/friends/v1/users/{id:long}/followers/count")]
    public async Task<object> FollowersCount(long id) => new { count = await db.Follows.CountAsync(f => f.FolloweeId == id) };

    [HttpGet("/_h/friends/v1/users/{id:long}/followings/count")]
    public async Task<object> FollowingsCount(long id) => new { count = await db.Follows.CountAsync(f => f.FollowerId == id) };

    
    [HttpGet("/_h/friends/v1/users/{id:long}/friends/statuses")]
    public async Task<object> FriendStatuses(long id)
    {
        var me = HttpContext.RequireUser();
        if (id != me.Id) throw ApiException.Forbidden(0, "Authorization has been denied for this request.");
        
        var ids = Request.Query["userIds"].Concat(Request.Query["userIds[]"]).SelectMany(v => (v ?? "").Split(','))
            .Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var data = new List<object>();
        foreach (var other in ids)
        {
            var (a, b) = me.Id < other ? (me.Id, other) : (other, me.Id);
            var status = await db.Friendships.AnyAsync(f => f.UserA == a && f.UserB == b) ? "Friends"
                : await db.FriendRequests.AnyAsync(r => r.FromUserId == me.Id && r.ToUserId == other) ? "RequestSent"
                : await db.FriendRequests.AnyAsync(r => r.FromUserId == other && r.ToUserId == me.Id) ? "RequestReceived"
                : "NotFriends";
            data.Add(new { id = other, status });
        }
        return new { data };
    }

    
    [HttpPost("/_h/friends/v1/user/following-exists")]
    public async Task<object> FollowingExists()
    {
        var me = HttpContext.RequireUser();
        using var doc = await JsonDocument.ParseAsync(Request.Body);
        var ids = JsonIds.Ids(doc.RootElement, "targetUserIds", 100);
        var following = await db.Follows.Where(f => f.FollowerId == me.Id && ids.Contains(f.FolloweeId)).Select(f => f.FolloweeId).ToListAsync();
        var followedBy = await db.Follows.Where(f => f.FolloweeId == me.Id && ids.Contains(f.FollowerId)).Select(f => f.FollowerId).ToListAsync();
        return new { followings = ids.Select(i => new { isFollowing = following.Contains(i), isFollowed = followedBy.Contains(i), userId = i }) };
    }

    
    
    

    [HttpGet("/_h/apis/access-management/v1/upsell-feature-access")]
    public async Task<IActionResult> UpsellFeatureAccess([FromQuery] string? featureName, [FromServices] Data.AppDb db)
    {
        var me = HttpContext.RequireUser();
        
        
        if (featureName == "IsRobloxPlusSubscribed")
        {
            var plus = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.PremiumMemberships, m => m.UserId == me.Id && m.ExpiresAt > DateTime.UtcNow);
            return Ok(new { featureName, access = plus ? "Granted" : "Actionable", recourse = (object?)null,
                recourses = plus ? null : new[] { new { action = "Subscription" } }, v2Recourses = plus ? null : new[] { new[] { new { action = "Subscription" } } }, shouldPrompt = !plus });
        }
        return Ok(new { featureName, access = "Denied", recourse = (object?)null, recourses = (object?)null, v2Recourses = (object?)null, shouldPrompt = false });
    }
}
