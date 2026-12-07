using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;









[ApiController]
public class GameJoinController(AppDb db, IConfiguration config, GameJobs jobs, CreatorStore store, RobloxAssetFetch assetFetch) : ControllerBase
{
    const int Loading = 1, Ready = 2, CannotJoin = 12;

    public record JoinRequest(long PlaceId, string? GameJoinAttemptId, string? GameId, string? AccessCode = null, string? LinkCode = null);

    [HttpPost("/_h/gamejoin/v1/join-game")]
    [HttpPost("/_h/gamejoin/v1/join-game-instance")]
    [HttpPost("/_h/gamejoin/v1/join-play-together-game")]
    [HttpPost("/_h/gamejoin/v1/join-private-game")]
    public async Task<object> Join(JoinRequest req)
    {
        var me = HttpContext.RequireUser();
        object Refuse(string message) => new { jobId = (string?)null, status = CannotJoin, message };
        PrivateServer? room = null;
        if (!string.IsNullOrEmpty(req.AccessCode) || !string.IsNullOrEmpty(req.LinkCode))
        {
            room = store.Shared().PrivateServers.FirstOrDefault(p => p.AccessCode.ToString() == req.AccessCode || (p.LinkCode.Length > 0 && p.LinkCode == req.LinkCode));
            if (room is null || !room.Active) return Refuse("That private server is not available.");
            var allowed = room.OwnerId == me.Id || (room.LinkCode.Length > 0 && room.LinkCode == req.LinkCode) || room.Users.Contains(me.Id)
                || room.FriendsAllowed && await db.Friendships.AnyAsync(f => (f.UserA == me.Id && f.UserB == room.OwnerId) || (f.UserA == room.OwnerId && f.UserB == me.Id));
            if (!allowed) return Refuse("You have not been invited to this private server.");
        }
        var placeId = room?.PlaceId ?? req.PlaceId;
        var shared = store.Shared();
        
        var sub = shared.SubPlaces.TryGetValue(placeId, out var owner) ? owner : 0;
        var game = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => (sub == 0 ? e.RootPlaceId == placeId : e.Id == sub)
            && (e.IsPublic || room != null || (e.CreatorType == CreatorType.User && e.CreatorTargetId == me.Id)));
        if (game is null) return Refuse("You cannot join this experience.");
        var data = store.Read(game.Id);
        if (data.IsBanned(me.Id)) return Refuse("You are banned from this experience.");
        var part = sub == 0 ? null : data.Places.FirstOrDefault(p => p.PlaceId == placeId);
        var placeFile = part is not null ? (part.Published > 0 ? store.PlaceFile(game.Id, placeId, part.Published) : null)
            : data.Published > 0 ? store.PlaceFile(game.Id, data.Published) : null;
        assetFetch.Warm(placeFile, placeId);
        var job = jobs.Join(placeId, game.MaxPlayers, placeFile, Guid.TryParse(req.GameId, out var wanted) ? wanted : null,
            Path.Combine(store.Root, "datastores", game.Id.ToString()), room?.Id);
        if (job is null) return Refuse("This experience has no server.");
        
        if (!GameJobs.Listening(job.Port)) return new { jobId = job.Id.ToString(), status = Loading, message = (string?)null };

        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == me.Id);
        if (await Endpoint(job.Port) is not { } endpoint) return Refuse("This server cannot be reached from outside its network yet.");
        var (address, serverPort) = endpoint;
        if (config.GetValue<int?>("Rcc:DebugServerPort") is int debugPort) serverPort = debugPort;
        var jobId = job.Id.ToString();
        var ownDomain = new[] { config["Site:Domains"], config["Site:Domain"], config["Site:Aliases"] }
            .SelectMany(s => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .FirstOrDefault(d => Request.Host.Host.Equals(d, StringComparison.OrdinalIgnoreCase) || Request.Host.Host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase))
            ?? config["Site:Domain"];
        var site = $"https://www.{ownDomain}/";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var premium = await db.PremiumMemberships.AnyAsync(m => m.UserId == user.Id && m.ExpiresAt > DateTime.UtcNow);
        return new
        {
            jobId,
            status = Ready,
            message = (string?)null,
            joinScriptUrl = "",
            authenticationUrl = "",
            authenticationTicket = "",
            
            joinScript = WithServerKey(new Dictionary<string, object>
            {
                ["ClientPort"] = 0,
                ["MachineAddress"] = address,
                ["ServerPort"] = serverPort,
                ["ServerConnections"] = new[] { new Dictionary<string, object> { ["Address"] = address, ["Port"] = serverPort } },
                ["UdmuxEndpoints"] = Array.Empty<object>(),
                ["DirectServerReturn"] = true,
                ["PingUrl"] = "",
                ["PingInterval"] = 120,
                ["UserName"] = user.Username,
                ["DisplayName"] = user.DisplayName,
                ["UserId"] = user.Id,
                ["CharacterAppearanceId"] = user.Id,
                ["ClientTicket"] = JoinTickets.Issue(user.Id),
                ["GameId"] = jobId,
                ["PlaceId"] = placeId,
                ["UniverseId"] = game.Id,
                ["BaseUrl"] = site,
                ["ChatStyle"] = "ClassicAndBubble",
                ["GameChatType"] = "AllUsers",
                ["CreatorId"] = game.CreatorTargetId,
                ["CreatorTypeEnum"] = game.CreatorType.ToString(),
                ["MembershipType"] = premium ? "Premium" : "None",
                ["HasVerifiedBadge"] = user.HasVerifiedBadge,
                ["AccountAge"] = Math.Max(0, today.DayNumber - DateOnly.FromDateTime(user.CreatedAt).DayNumber),
                ["IsUnknownOrUnder13"] = user.IsUnder13,
                ["SuperSafeChat"] = false,
                ["SessionId"] = Guid.NewGuid().ToString(),
                ["DataCenterId"] = 0,
                ["FollowUserId"] = 0,
                ["IsRobloxPlace"] = false,
                ["GenerateTeleportJoin"] = false,
            }),
        };
    }

    Dictionary<string, object> WithServerKey(Dictionary<string, object> joinScript)
    {
        // the key of the RyzonRCC build the jobs run
        var file = Rbx.Api.Infrastructure.RyzonRcc.PublicKeyFile(config);
        if (file is null) return joinScript;
        var key = System.IO.File.ReadAllText(file).Trim();
        var id = config.GetValue("Rcc:PublicKeyVersion", 7);
        joinScript["ClientPublicKeyData"] = System.Text.Json.JsonSerializer.Serialize(new
        {
            creationTime = DateTime.UtcNow.ToString("HH:mm MM/dd/yyyy", System.Globalization.CultureInfo.InvariantCulture),
            applications = new { RakPeer = new { versions = new[] { new { id, value = key, allowed = true } }, send = id, revert = id } },
        });
        return joinScript;
    }

    
    async Task<(string Address, int Port)?> Endpoint(int port)
    {
        var address = config.GetValue("Rcc:Address", "127.0.0.1")!;
        
        var tunnelled = Request.Headers["CF-Connecting-IP"].FirstOrDefault();
        var from = tunnelled ?? HttpContext.Connection.RemoteIpAddress?.ToString();
        var sameHost = tunnelled is null && HttpContext.Connection.RemoteIpAddress is { } direct && System.Net.IPAddress.IsLoopback(direct);
        var localClients = (config["Rcc:LocalClients"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var onNetwork = sameHost || localClients.Contains(from);
        
        var usable = !System.Net.IPAddress.TryParse(address, out var parsed) || !(System.Net.IPAddress.IsLoopback(parsed) || parsed.Equals(System.Net.IPAddress.Any));
        var outside = config["Rcc:PublicAddress"];
        if (onNetwork || string.IsNullOrWhiteSpace(outside))
        {
            
            if (!sameHost && (!usable || localClients.Length > 0 && !onNetwork)) return null;
            return (address, port);
        }
        var offset = port - config.GetValue("Rcc:Port", 53640);
        if (offset < 0 || offset >= config.GetValue("Rcc:PublicPorts", 1)) return null;
        
        var ip = (await System.Net.Dns.GetHostAddressesAsync(outside, System.Net.Sockets.AddressFamily.InterNetwork)).FirstOrDefault();
        return (ip?.ToString() ?? outside, config.GetValue("Rcc:PublicPort", config.GetValue("Rcc:Port", 53640)) + offset);
    }

    
    [HttpPost("/_h/gamejoin/v1/leave-game")]
    public object Leave()
    {
        var me = HttpContext.RequireUser();
        return new { left = jobs.Leave(me.Id) };
    }

    public record TicketCheck(long UserId, string? Ticket);

    
    [HttpPost("/_h/gamejoin/v1/verify-ticket")]
    public async Task<object> VerifyTicket(TicketCheck check)
    {
        var valid = JoinTickets.Valid(check.UserId, check.Ticket);
        var user = valid ? await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == check.UserId) : null;
        return new
        {
            valid = valid && user is not null,
            voiceEnabled = user is not null && VoicePermissions.Enabled(user.IsUnder13, user.Settings,
                config.GetValue("Voice:NativeEnabled", false)),
        };
    }

    public record VoiceStateRequest(long[]? Players);

    // Polled by game servers so that opting out and blocking take effect during a session.
    [HttpPost("/_h/gamejoin/v1/voice-state")]
    public async Task<IActionResult> VoiceState(VoiceStateRequest request)
    {
        if (Request.Headers.ContainsKey("CF-Connecting-IP") || HttpContext.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
            return NotFound();
        var ids = (request.Players ?? []).Distinct().Take(700).ToList();
        var native = config.GetValue("Voice:NativeEnabled", false);
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.IsUnder13, u.Settings }).ToListAsync();
        var blocks = await db.UserBlocks.AsNoTracking()
            .Where(b => ids.Contains(b.BlockerId) || ids.Contains(b.BlockedId)).ToListAsync();
        return Ok(new
        {
            players = users.Select(u => new
            {
                userId = u.Id,
                enabled = VoicePermissions.Enabled(u.IsUnder13, u.Settings, native),
                blocked = blocks.Where(b => b.BlockerId == u.Id).Select(b => b.BlockedId)
                    .Concat(blocks.Where(b => b.BlockedId == u.Id).Select(b => b.BlockerId))
                    .Where(ids.Contains).Distinct().ToArray(),
            }).ToArray(),
        });
    }

    /// <summary>What the in-game player list shows next to each name: staff (admin icon), testers (everyone who signed up
    /// through the Discord Tester role has a linked Discord), Plus (premium icon) and the verified badge.</summary>
    [HttpPost("/_h/gamejoin/v1/player-flags")]
    public async Task<IActionResult> PlayerFlags(VoiceStateRequest request)
    {
        if (Request.Headers.ContainsKey("CF-Connecting-IP") || HttpContext.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
            return NotFound();
        var ids = (request.Players ?? []).Distinct().Take(700).ToList();
        var now = DateTime.UtcNow;
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.IsAdmin, u.HasVerifiedBadge }).ToListAsync();
        var plus = await db.PremiumMemberships.AsNoTracking().Where(p => ids.Contains(p.UserId) && p.ExpiresAt > now).Select(p => p.UserId).Distinct().ToListAsync();
        var testers = await db.EconomyAccounts.AsNoTracking().Where(a => ids.Contains(a.UserId) && a.DiscordId != null).Select(a => a.UserId).ToListAsync();
        return Ok(new
        {
            players = users.Select(u => new
            {
                userId = u.Id, admin = u.IsAdmin, verified = u.HasVerifiedBadge, plus = plus.Contains(u.Id), tester = testers.Contains(u.Id),
            }).ToArray(),
        });
    }

    public record Heartbeat(int Port, long[]? Players);

    
    
    [HttpPost("/_h/gamejoin/v1/job-heartbeat")]
    public async Task<IActionResult> Beat(Heartbeat beat)
    {
        if (Request.Headers.ContainsKey("CF-Connecting-IP") || HttpContext.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
            return NotFound();
        if (jobs.Beat(beat.Port, (beat.Players ?? []).Distinct().Take(700).ToArray()) is not { } seen) return Ok(new { known = false });
        var owning = store.Shared().SubPlaces.GetValueOrDefault(seen.PlaceId);
        var game = await db.Experiences.FirstOrDefaultAsync(e => owning == 0 ? e.RootPlaceId == seen.PlaceId : e.Id == owning);
        if (game is null) return Ok(new { known = false });
        var ids = seen.Joined.Concat(seen.Stayed).ToList();
        var real = await db.Users.Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        var plays = await db.ExperiencePlays.Where(p => p.ExperienceId == game.Id && real.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId);
        foreach (var id in real)
        {
            if (!plays.TryGetValue(id, out var play)) db.ExperiencePlays.Add(play = new ExperiencePlay { UserId = id, ExperienceId = game.Id });
            play.LastPlayedAt = DateTime.UtcNow;
            if (seen.Stayed.Contains(id)) play.SecondsPlayed += (long)seen.Since.TotalSeconds;
            else game.Visits++;
        }
        await db.SaveChangesAsync();
        return Ok(new { known = true });
    }

    public record BadgeAward(int Port, long UserId, long BadgeId);

    /// <summary>BadgeService:AwardBadge from a game server on this machine (loopback, not through the tunnel). The badge
    /// must belong to the experience that server is running.</summary>
    [HttpPost("/_h/gamejoin/v1/award-badge")]
    public async Task<IActionResult> AwardBadge(BadgeAward award)
    {
        if (Request.Headers.ContainsKey("CF-Connecting-IP") || HttpContext.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
            return NotFound();
        if (jobs.ByPort(award.Port) is not { } job) return Ok(new { awarded = false, error = "This server is not a known game server." });
        var owning = store.Shared().SubPlaces.GetValueOrDefault(job.PlaceId);
        var game = await db.Experiences.FirstOrDefaultAsync(e => owning == 0 ? e.RootPlaceId == job.PlaceId : e.Id == owning);
        var badge = await db.Badges.FirstOrDefaultAsync(b => b.Id == award.BadgeId);
        if (game is null || badge is null || badge.UniverseId != game.Id) return Ok(new { awarded = false, error = $"The badgeId {award.BadgeId} is invalid" });
        if (!badge.IsEnabled) return Ok(new { awarded = false, error = "This badge is disabled." });
        var user = await db.Users.AsNoTracking().Where(u => u.Id == award.UserId).Select(u => new { u.Id, Name = u.Username }).FirstOrDefaultAsync();
        if (user is null) return Ok(new { awarded = false, error = "Unknown user." });
        if (await db.UserBadges.AnyAsync(b => b.UserId == award.UserId && b.BadgeId == award.BadgeId))
            return Ok(new { awarded = false, already = true });
        db.UserBadges.Add(new UserBadge { UserId = award.UserId, BadgeId = award.BadgeId });
        await db.SaveChangesAsync();
        return Ok(new { awarded = true, message = $"{user.Name} won the \"{badge.Name}\" award!" });
    }

    [HttpGet("/_h/apis/universes/v1/places/{placeId:long}/universe")]
    public async Task<object> PlaceUniverse(long placeId) =>
        new { universeId = store.Shared().SubPlaces.TryGetValue(placeId, out var of) ? of
            : await db.Experiences.AsNoTracking().Where(e => e.RootPlaceId == placeId).Select(e => (long?)e.Id).FirstOrDefaultAsync() };
}
