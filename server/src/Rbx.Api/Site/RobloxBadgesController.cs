using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;







[ApiController]
public class RobloxBadgesController(AppDb db) : ControllerBase
{
    static readonly Lazy<Dictionary<int, JsonObject>> Official = new(() =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "roblox-badges.json")))!.AsArray()
            .Select(n => n!.AsObject()).ToDictionary(o => o["id"]!.GetValue<int>()));

    public const int Friendship = 2, Homestead = 6, Bricksmith = 7, Veteran = 12, WelcomeToTheClub = 18;

    
    public static async Task<List<int>> EarnedAsync(AppDb db, long userId, DateTime now)
    {
        var earned = new List<int>();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.CreatedAt }).FirstOrDefaultAsync();
        if (user is null) return earned;
        if (await db.Friendships.CountAsync(f => f.UserA == userId || f.UserB == userId) >= 20) earned.Add(Friendship);
        var topVisits = await db.Experiences.Where(e => e.CreatorType == CreatorType.User && e.CreatorTargetId == userId).MaxAsync(e => (long?)e.Visits) ?? 0;
        if (topVisits >= 100) earned.Add(Homestead);
        if (topVisits >= 1000) earned.Add(Bricksmith);
        if (user.CreatedAt <= now.AddYears(-1)) earned.Add(Veteran);
        if (await db.PremiumMemberships.AnyAsync(p => p.UserId == userId)) earned.Add(WelcomeToTheClub);
        return earned;
    }

    [HttpGet("/_h/accountinformation/v1/users/{id:long}/roblox-badges")]
    [HttpGet("/v1/users/{id:long}/roblox-badges")]
    public async Task<object> RobloxBadges(long id) =>
        (await EarnedAsync(db, id, DateTime.UtcNow)).Where(Official.Value.ContainsKey).Select(b => Official.Value[b]).ToList();

    
    static readonly Dictionary<SocialNetwork, string[]> Hosts = new()
    {
        [SocialNetwork.Facebook] = ["facebook.com", "www.facebook.com"],
        [SocialNetwork.Twitter] = ["twitter.com", "www.twitter.com", "x.com"],
        [SocialNetwork.YouTube] = ["youtube.com", "www.youtube.com"],
        [SocialNetwork.Twitch] = ["twitch.tv", "www.twitch.tv"],
    };

    
    public static string? Validate(SocialNetwork n, string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || !Hosts[n].Contains(u.Host.ToLowerInvariant()) || u.AbsolutePath.Length < 2)
            throw ApiException.BadRequest(1, $"Invalid {n} link.");
        return u.ToString();
    }

    [HttpGet("/_h/accountinformation/v1/users/{id:long}/promotion-channels")]
    [HttpGet("/v1/users/{id:long}/promotion-channels")]
    public async Task<object> PromotionChannels(long id)
    {
        var links = await db.UserSocialLinks.AsNoTracking().Where(l => l.UserId == id).ToDictionaryAsync(l => l.Network, l => l.Url);
        return new
        {
            facebook = links.GetValueOrDefault(SocialNetwork.Facebook), twitter = links.GetValueOrDefault(SocialNetwork.Twitter),
            youtube = links.GetValueOrDefault(SocialNetwork.YouTube), twitch = links.GetValueOrDefault(SocialNetwork.Twitch),
            promotionChannelsVisibilityPrivacy = "AllUsers",
        };
    }

    public record PromotionChannelsRequest(string? Facebook, string? Twitter, string? YouTube, string? Twitch);

    
    [HttpPost("/v1/promotion-channels")]
    [HttpPost("/_h/accountinformation/v1/promotion-channels")]
    public async Task<object> SetPromotionChannels(PromotionChannelsRequest req)
    {
        var me = HttpContext.RequireUser();
        var wanted = new Dictionary<SocialNetwork, string?>
        {
            [SocialNetwork.Facebook] = Validate(SocialNetwork.Facebook, req.Facebook), [SocialNetwork.Twitter] = Validate(SocialNetwork.Twitter, req.Twitter),
            [SocialNetwork.YouTube] = Validate(SocialNetwork.YouTube, req.YouTube), [SocialNetwork.Twitch] = Validate(SocialNetwork.Twitch, req.Twitch),
        };
        await using var t = await db.Database.BeginTransactionAsync();
        await db.UserSocialLinks.Where(l => l.UserId == me.Id).ExecuteDeleteAsync();
        db.UserSocialLinks.AddRange(wanted.Where(w => w.Value is not null).Select(w => new UserSocialLink { UserId = me.Id, Network = w.Key, Url = w.Value! }));
        await db.SaveChangesAsync();
        await t.CommitAsync();
        return await PromotionChannels(me.Id);
    }
}
