using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

/// <summary>
/// The endpoints the unmodified Roblox engine (Windows RobloxPlayerBeta / Android / iOS) calls beyond the web site:
/// the legacy PlaceLauncher handshake, v2 join aliases, heartbeat-session, join preloading, universe chat,
/// presence streaming, deeplinks and share links, secured settings, and assorted "is this allowed?" probes.
/// Rokori's method: leave the engine untouched, point its BaseUrl at us, and answer every service host it derives.
/// Most of these return safe, Roblox-shaped defaults; the join handshake delegates to <see cref="GameJoinController"/>.
/// </summary>
[ApiController]
public class ClientEndpointsController(AppDb db, IServiceProvider sp, IConfiguration config, AvatarRender render) : ControllerBase
{
    // ---- legacy launcher: Game/PlaceLauncher.ashx?request=RequestGame|RequestGameJob|RequestPrivateGame|RequestFollowUser ----
    // Same contract the stock engine uses against roblox.com (what Rokori relies on): the engine is started with
    //   -a <auth>/Login/Negotiate.ashx -t <ticket> -j <PlaceLauncher url>, calls this, then fetches joinScriptUrl.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Json, DateTime Expires)> Scripts = new();

    string Site()
    {
        var cfg = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var host = Request.Host.Host;
        var domain = new[] { cfg["Site:Domains"], cfg["Site:Domain"], cfg["Site:Aliases"] }
            .SelectMany(d => (d ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .FirstOrDefault(d => host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase))
            ?? cfg["Site:Domain"] ?? host;
        var local = host is "localhost" or "127.0.0.1";
        return local ? $"{Request.Scheme}://{Request.Host}" : $"https://www.{domain}";
    }

    [HttpGet("/_h/assetgame/Game/PlaceLauncher.ashx")]
    [HttpPost("/_h/assetgame/Game/PlaceLauncher.ashx")]
    [HttpGet("/_h/gamejoin/Game/PlaceLauncher.ashx")]
    [HttpPost("/_h/gamejoin/Game/PlaceLauncher.ashx")]
    [HttpGet("/Game/PlaceLauncher.ashx")]
    [HttpPost("/Game/PlaceLauncher.ashx")]
    public async Task<object> PlaceLauncher([FromQuery] string? request, [FromQuery] long placeId = 0, [FromQuery] string? gameId = null,
        [FromQuery] string? accessCode = null, [FromQuery] string? linkCode = null, [FromQuery] long placeid = 0, [FromQuery] string? jobId = null)
    {
        var me = HttpContext.RequireUser();
        var join = ActivatorUtilities.CreateInstance<GameJoinController>(sp);
        join.ControllerContext = ControllerContext;
        var r = await join.Join(new GameJoinController.JoinRequest(placeId != 0 ? placeId : placeid, null, gameId ?? jobId, accessCode, linkCode));
        var json = System.Text.Json.JsonSerializer.SerializeToElement(r);
        string? Str(string k) => json.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
        var status = json.GetProperty("status").GetInt32();
        var site = Site();
        string joinUrl = "";
        if (status == 2 && json.TryGetProperty("joinScript", out var script))
        {
            var now = DateTime.UtcNow;
            foreach (var (k, v) in Scripts) if (v.Expires < now) Scripts.TryRemove(k, out _);
            var token = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            Scripts[token] = (script.GetRawText(), now.AddMinutes(2));
            joinUrl = $"{site}/Game/Join.ashx?t={token}";
        }
        return new
        {
            jobId = Str("jobId"),
            status,
            joinScriptUrl = joinUrl,
            authenticationUrl = status == 2 ? $"{site}/Login/Negotiate.ashx" : "",
            authenticationTicket = status == 2 ? LaunchTickets.Issue(me, DateTime.UtcNow) : "",
            message = Str("message"),
        };
    }

    // The join script the engine fetches from joinScriptUrl (plain JSON; the stock RCC would prefix a --rbxsig% line)
    [HttpGet("/_h/assetgame/Game/Join.ashx")]
    [HttpGet("/_h/gamejoin/Game/Join.ashx")]
    [HttpGet("/Game/Join.ashx")]
    public IActionResult JoinScript([FromQuery] string? t)
    {
        if (t is null || !Scripts.TryRemove(t, out var found) || found.Expires < DateTime.UtcNow) return NotFound();
        return Content(found.Json, "text/plain");
    }

    // Engine "-a" authentication URL: ?suggest=<ticket> redeems a launch ticket and sets the session cookie
    [HttpGet("/_h/auth/Login/Negotiate.ashx")]
    [HttpGet("/_h/assetgame/Login/Negotiate.ashx")]
    [HttpGet("/Login/Negotiate.ashx")]
    public async Task<IActionResult> Negotiate([FromQuery] string? suggest)
    {
        var auth = ActivatorUtilities.CreateInstance<Rbx.Api.Controllers.AuthController>(sp);
        auth.ControllerContext = ControllerContext;
        await auth.RedeemTicket(new Rbx.Api.Controllers.AuthController.RedeemRequest(suggest));
        return Content(string.Empty, "text/plain");
    }

    // ---- v2 / extra join variants map onto the same handshake ----
    [HttpPost("/_h/gamejoin/v2/join-game")]
    [HttpPost("/_h/gamejoin/v2/join-game-instance")]
    [HttpPost("/_h/gamejoin/v2/join-private-game")]
    [HttpPost("/_h/gamejoin/v2/join-reserved-game")]
    [HttpPost("/_h/gamejoin/v1/join-reserved-game")]
    [HttpPost("/_h/gamejoin/v1/join-private-party")]
    [HttpPost("/_h/gamejoin/v1/play-with-party")]
    [HttpPost("/_h/gamejoin/v1/play-with-user")]
    [HttpPost("/_h/gamejoin/v2/play-with-user")]
    [HttpPost("/_h/gamejoin/v1/join-team-test")]
    public async Task<object> JoinV2([FromBody] GameJoinController.JoinRequest req)
    {
        var join = ActivatorUtilities.CreateInstance<GameJoinController>(sp);
        join.ControllerContext = ControllerContext;
        return await join.Join(req);
    }

    [HttpPost("/_h/gamejoin/v1/join-party-voice")]
    [HttpPost("/_h/gamejoin/v2/join-party-voice")]
    public object PartyVoice() => new { status = 12, message = "Voice is not available." };

    [HttpGet("/_h/gamejoin/v1/game-start-info")]
    [HttpGet("/_h/apis/gamejoin/v1/game-start-info")]
    public object GameStartInfo() => new { };

    [HttpGet("/_h/apis/experience-join-preloading/v1/places/{placeId:long}/dependencies")]
    public object Preload(long placeId) => new { placeId, dependencies = Array.Empty<object>(), data = Array.Empty<object>() };

    // ---- session keep-alive ----
    [HttpPost("/_h/apis/heartbeat-session/v1/start")]
    [HttpPost("/_h/apis/heartbeat-session/v1/heartbeat")]
    [HttpPost("/_h/apis/heartbeat-session/v1/end")]
    public object HeartbeatSession() => new { status = "Normal", notifications = Array.Empty<object>() }; // ScreenTime client: wants a status and a notifications array

    // The engine's HeatmapBackendClient (heatmapType/heatmapName/bins/normDivisor/placeVersion), not user presence: no heatmaps, so 404
    [HttpGet("/_h/apis/streaming-presence-service/v1/presence")]
    [HttpPost("/_h/apis/streaming-presence-service/v1/presence")]
    public IActionResult StreamingPresence() => NotFound();

    // ---- universe chat (in-experience chat channels) ----
    [HttpGet("/_h/apis/universe-chat-api/v1/universe-chat-settings")]
    public object UniverseChatSettings() => new { globalChatEnabled = true, presetChatStatus = "Enabled" };

    [HttpPost("/_h/apis/universe-chat-messaging-api/v1/allocate-channel")]
    [HttpPost("/_h/apis/universe-chat-messaging-api/v2/allocate-channel")]
    public object AllocateChannel() => new { channelId = Guid.NewGuid().ToString(), ttlSeconds = 300 };

    [HttpPost("/_h/apis/universe-chat-messaging-api/v1/channel-heartbeat")]
    [HttpPost("/_h/apis/universe-chat-messaging-api/v2/channel-heartbeats")]
    [HttpPost("/_h/apis/universe-chat-messaging-api/v1/ingest-messages")]
    public object ChannelBeat() => new { success = true };

    [HttpPost("/_h/apis/universe-chat-messaging-api/v1/get-messages")]
    public object ChatMessages() => new { messages = Array.Empty<object>() };

    [HttpGet("/_h/apis/preset-chat/v1/preset-chat-config")]
    [HttpGet("/_h/apis/preset-chat/v1/preset-chat-options")]
    public object PresetChat() => new { enabled = false, options = Array.Empty<object>() };

    // ---- deeplinks / share links ----
    [HttpGet("/_h/apis/sharelinks/v1/resolve-link")]
    [HttpPost("/_h/apis/sharelinks/v1/resolve-link")]
    public object ResolveShareLink() => new { status = "Invalid", linkType = (string?)null };

    [HttpPost("/_h/apis/deeplinks/v2/resolve")]
    [HttpGet("/_h/apis/deeplinks/v2/resolve")]
    public object ResolveDeeplink() => new { type = "None", data = new { } };

    [HttpGet("/_h/apis/deeplinks/v2/rcc/expiring")]
    public object DeeplinkExpiring() => new { expired = false };

    // ---- access / policy probes ----
    [HttpPost("/_h/apis/access-management/v1/pairwise-feature-access")]
    [HttpPost("/_h/apis/access-management/v1/user-owner-feature-access")]
    public object PairwiseAccess() => new { access = Array.Empty<object>(), features = Array.Empty<object>() };

    [HttpGet("/_h/apis/abuse-reporting/v1/create-abuse-report")]
    [HttpPost("/_h/apis/abuse-reporting/v1/create-abuse-report")]
    [HttpPost("/_h/apis/abuse-reporting/v2/abuse-report")]
    public object AbuseReport() => new { success = true };

    [HttpPost("/_h/apis/trade-screening-service/v1/assess")]
    public object TradeAssess() => new { allowed = true };

    [HttpGet("/_h/apis/user-segmentation-api/v1/players/{id:long}/segments")]
    public object Segments(long id) => new { segments = Array.Empty<string>() };

    [HttpGet("/_h/apis/continuation-token-service/v1/tokens")]
    [HttpPost("/_h/apis/continuation-token-service/v1/tokens")]
    public object ContinuationTokens() => new { token = Guid.NewGuid().ToString("N") };

    // ---- client settings extras ----
    [HttpGet("/_h/clientsettings/v2/client-version/{name}/channel/{channel}")]
    [HttpGet("/_h/clientsettingscdn/v2/client-version/{name}/channel/{channel}")]
    public IActionResult ClientVersionChannel(string name, string channel) =>
        Redirect($"/_h/clientsettings/v2/client-version/{name}");

    [HttpGet("/_h/clientsettings/v2/settings/application/{name}/bucket/{bucket}")]
    [HttpGet("/_h/clientsettingscdn/v2/settings/application/{name}/bucket/{bucket}")]
    public IActionResult BucketSettings(string name, string bucket) => Redirect($"/_h/clientsettings/v2/settings/application/{name}");

    [HttpGet("/_h/clientsettings/v2/settings/secured-settings/{name}")]
    [HttpGet("/_h/clientsettings/v2/settings/secured-settings/{name}/bucket/{bucket}")]
    [HttpGet("/_h/clientsettingscdn/v2/settings/secured-settings/{name}")]
    [HttpGet("/_h/clientsettingscdn/v2/settings/secured-settings/{name}/bucket/{bucket}")]
    public object Secured(string name) => new { applicationSettings = new { } };

    // ---- friends helpers the client calls in-game ----
    [HttpGet("/_h/friends/v1/user/{userId:long}/multiget-are-friends")]
    public async Task<object> AreFriends(long userId, [FromQuery] long[] userIds)
    {
        var ids = userIds.Distinct().Take(200).ToArray();
        var friends = await db.Friendships.AsNoTracking()
            .Where(f => (f.UserA == userId && ids.Contains(f.UserB)) || (f.UserB == userId && ids.Contains(f.UserA)))
            .Select(f => f.UserA == userId ? f.UserB : f.UserA).ToListAsync();
        return new { data = ids.Select(i => new { id = i, isFriend = friends.Contains(i) }) };
    }

    [HttpGet("/_h/friends/v1/users/{userId:long}/friendsWhoPlayed")]
    public object FriendsWhoPlayed(long userId) => new { data = Array.Empty<object>() };

    // ---- Discord Rich Presence: the client forwards `activity` to Discord's local IPC (SET_ACTIVITY) ----
    // "Playing" card: app name (set in the Discord developer portal), details = experience, state, large = experience icon, small = player avatar,
    // elapsed timer, and up to two buttons. Config: Discord:RpcApplicationId (falls back to Discord:ClientId), Discord:InviteUrl, Presence:State.
    [HttpGet("/_h/apis/discord-presence/v1/activity")]
    public async Task<object> DiscordActivity([FromQuery] long placeId = 0)
    {
        var me = HttpContext.RequireUser();
        var site = Site();
        string Abs(string? u) => string.IsNullOrEmpty(u) ? "" : u.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? u : site + u;
        var exp = placeId == 0 ? null : await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.RootPlaceId == placeId);
        var avatar = await render.Avatar2dUrl(db, me.Id, "AvatarHeadshot", 150);
        var buttons = new List<object> { new { label = "Website", url = site } };
        if (config["Discord:InviteUrl"] is { Length: > 0 } invite) buttons.Add(new { label = "Discord", url = invite });
        return new
        {
            applicationId = config["Discord:RpcApplicationId"] ?? config["Discord:ClientId"] ?? "",
            activity = new
            {
                type = 0,
                details = exp?.Name ?? "Ryzon",
                state = config["Presence:State"] ?? "Playing on the 2026 client",
                timestamps = new { start = DateTimeOffset.UtcNow.ToUnixTimeSeconds() },
                assets = new
                {
                    large_image = Abs(PlatformController.DefaultGameIcon), large_text = exp?.Name ?? "Ryzon",
                    small_image = Abs(avatar), small_text = me.Username,
                },
                buttons,
            },
        };
    }
}
