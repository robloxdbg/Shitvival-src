using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
public class GameServicesController(AppDb db, CreatorStore store) : ControllerBase
{
    static readonly string[] Lookups =
    [
        "/_h/apis/game-passes/v1/game-passes:batchGetOwnership", "/_h/apis/game-passes/v1/game-passes:batchGet",
        "/_h/apis/asset-permissions-api/v1/assets/check-permissions", "/_h/apis/event-subscription/v1/subscribe",
        "/_h/apis/user-blocking-api/v1/users/batch-check-reciprocal-block",
        "/_h/apis/player-hydration-service/v1/players/signed",
    ];

    
    public static bool IsLookup(PathString path) => Lookups.Any(l => path.Equals(l, StringComparison.OrdinalIgnoreCase));

    [HttpGet("/_h/apis/game-passes/v1/game-passes:batchGetOwnership"), HttpPost("/_h/apis/game-passes/v1/game-passes:batchGetOwnership")]
    public object PassOwnership() => new { ownershipIdentifiers = Array.Empty<object>() };

    [HttpGet("/_h/apis/game-passes/v1/game-passes:batchGet"), HttpPost("/_h/apis/game-passes/v1/game-passes:batchGet")]
    public object Passes() => new { gamePasses = Array.Empty<object>(), nextPageToken = (string?)null };

    [HttpGet("/_h/apis/developer-products/v1/developer-products/batch")]
    [HttpGet("/_h/apis/developer-products/v2/universes/{universeId:long}/developerproducts")]
    public object Products() => new { developerProducts = Array.Empty<object>() };

    [HttpGet("/_h/apis/developer-products/v1/universes/{universeId:long}/price-levels")]
    public object PriceLevels() => new { priceLevels = Array.Empty<object>() };

    [HttpPost("/_h/apis/asset-permissions-api/v1/assets/check-permissions")]
    public async Task<object> Permissions([FromBody] JsonElement body)
    {
        // answered for the signed-in user (whatever subject is named): only a place's owner may edit it. The game page shows
        // "Shut Down" on servers from this, so it must not say yes to everyone.
        var me = HttpContext.CurrentUserOrNull();
        var results = new List<object>();
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("requests", out var r) && r.ValueKind == JsonValueKind.Array)
            foreach (var req in r.EnumerateArray().Take(100))
            {
                long assetId = 0;
                if (req.ValueKind == JsonValueKind.Object && req.TryGetProperty("assetId", out var a))
                    assetId = a.ValueKind == JsonValueKind.Number && a.TryGetInt64(out var n) ? n : long.TryParse(a.ToString(), out var s) ? s : 0;
                var allowed = me is not null && assetId > 0 && await PlacePermissions.CanManagePlace(db, store, assetId, me.Id);
                results.Add(new { value = new { status = allowed ? "HasPermission" : "NoPermission" } });
            }
        return new { results };
    }

    /// <summary>"Shut Down This Server" on the game page: the experience's owner for any of its servers, a private server's
    /// owner for that private server. Everyone else is refused.</summary>
    [HttpPost("/_h/apis/matchmaking-api/v1/game-instances/shutdown"), HttpPost("/_h/apis/matchmaking/v1/game-instances/shutdown")]
    public async Task<IActionResult> ShutdownServer([FromServices] GameJobs jobs)
    {
        var me = HttpContext.RequireUser();
        string? placeText = null, gameText = null, privateText = null;
        if (Request.HasFormContentType)
        {
            var form = await Request.ReadFormAsync();
            placeText = form["placeId"]; gameText = form["gameId"]; privateText = form["privateServerId"];
        }
        else
        {
            using var doc = await JsonDocument.ParseAsync(Request.Body);
            string? Field(string k) => doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(k, out var v) ? v.ToString() : null;
            placeText = Field("placeId"); gameText = Field("gameId"); privateText = Field("privateServerId");
        }
        if (!long.TryParse(placeText, out var placeId) || !Guid.TryParse(gameText, out var jobId))
            return BadRequest(new { errors = new[] { new { code = 1, message = "Invalid request." } } });

        var job = jobs.All(placeId).FirstOrDefault(j => j.Id == jobId);
        if (job is null) return NotFound(new { errors = new[] { new { code = 2, message = "Server not found." } } });
        var allowed = await PlacePermissions.CanManagePlace(db, store, placeId, me.Id)
            || (job.PrivateId is { } room && long.TryParse(privateText, out var asked) && asked == room
                && store.Shared().PrivateServers.Any(p => p.Id == room && p.OwnerId == me.Id));
        if (!allowed) return StatusCode(403, new { errors = new[] { new { code = 3, message = "You do not have permission to shut down this server." } } });
        jobs.Shutdown(placeId, jobId);
        return Ok(new { });
    }

    
    [HttpGet("/_h/friends/v1/user/{userId:long}/multiget-are-trusted-friends")]
    public async Task<object> TrustedFriends(long userId, [FromQuery] string? userids = null)
    {
        var ids = (userids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Take(200).ToList();
        var mine = await Rbx.Api.Site.Trust.Mutual(db, userId, ids);
        return new { trustedFriendsId = mine };
    }

    
    [HttpDelete("/_h/friends/v1/my/new-friend-requests")]
    public object SeenRequests() => new { };

    
    [HttpGet("/_h/games/v1/private-servers/enabled-in-universe/{universeId:long}")]
    public object PrivateServers(long universeId, [FromServices] Rbx.Api.Infrastructure.CreatorStore store) => new { privateServersEnabled = store.Read(universeId).PrivateServers };

    [HttpGet("/_h/apis/community-links/v1/universes/{universeId:long}/community")]
    public object Community(long universeId) => new { };

    [HttpGet("/_h/apis/game-passes/v1/universes/{universeId:long}/game-passes")]
    public object UniversePasses(long universeId, [FromServices] Rbx.Api.Infrastructure.CreatorStore store) => new
    {
        gamePasses = store.Read(universeId).GamePasses.Where(p => p.ForSale).Select(p => new
        { id = p.Id, name = p.Name, displayName = p.Name, displayDescription = p.Description, price = p.Price, isForSale = true, isOwned = false, productId = p.Id }),
        nextPageToken = (string?)null,
    };

    [HttpGet("/_h/apis/v1/subscriptions/active-subscription-products")]
    public object Subscriptions() => new { subscriptionProducts = Array.Empty<object>() };

    [HttpGet("/_h/games/v1/games/{universeId:long}/votes")]
    public async Task<object> Votes(long universeId) => new
    {
        id = universeId,
        upVotes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == universeId && v.Up),
        downVotes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == universeId && !v.Up),
    };

    [HttpPost("/_h/apis/event-subscription/v1/subscribe")]
    public object Subscribe() => new { };

    
    [HttpGet("/_h/gameinternationalization/v1/user-localization-settings/player-choice/{universeId:long}")]
    public object LanguageChoice() => new { };

    
    [HttpGet("/_h/voice/v1/settings/verify/show-age-verification-overlay/{universeId:long}")]
    public async Task<object> VoiceOverlay(long universeId, [FromServices] IConfiguration config)
    {
        // The client's own in-experience opt-in prompt: offered to signed-in 13+ players who have not opted in yet.
        var native = config.GetValue("Voice:NativeEnabled", false);
        var me = HttpContext.CurrentUserOrNull();
        var user = me is null ? null : await db.Users.AsNoTracking().Where(u => u.Id == me.Id).Select(u => new { u.IsUnder13, u.Settings }).FirstOrDefaultAsync();
        bool offer = native && user is not null && !user.IsUnder13 && !VoicePermissions.OptedIn(user.Settings);
        return new
        {
            showAgeVerificationOverlay = false, showVoiceInExperienceNudge = offer, showVoiceOptInOverlay = offer,
            universePlaceSupportsVoice = native, elegibleToSeeVoiceUpsell = offer,
        };
    }

    [HttpGet("/_h/apis/player-hydration-service/v1/players/signed")]
    [HttpPost("/_h/apis/player-hydration-service/v1/players/signed")]
    public async Task<object> PlayerHydrationSigned([FromQuery] string? userIds = null)
    {
        var ids = (userIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
        var users = ids.Count == 0
            ? []
            : await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
                .Select(u => new { u.Id, u.Username, u.DisplayName, u.HasVerifiedBadge }).ToListAsync();
        return new
        {
            players = users.Select(u => new
            {
                userId = u.Id,
                username = u.Username,
                displayName = u.DisplayName,
                hasVerifiedBadge = u.HasVerifiedBadge,
            }),
        };
    }
}
