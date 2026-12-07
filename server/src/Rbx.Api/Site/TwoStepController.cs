using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

/// <summary>
/// Roblox's twostepverification service (twostepverification.&lt;domain&gt; -> /_h/twostepverification), as the Settings > Security tab and the
/// login challenge call it. Response shapes were recorded from the real service. The one method Ryzon offers is the code the Email option
/// would send, delivered to the account's linked Discord instead (DiscordDmCodes); the UI's other options are not offered here.
/// </summary>
[ApiController]
public class TwoStepController(AppDb db, DiscordDm dm, TimeProvider clock) : ControllerBase
{
    /// <summary>The recorded /v1/metadata answer; options Ryzon does not provide are switched off.</summary>
    static readonly JsonObject Metadata = JsonNode.Parse("""
    {"twoStepVerificationEnabled":true,"authenticatorQrCodeSize":"420x420","emailCodeLength":6,"authenticatorCodeLength":6,
     "authenticatorHelpSiteAddress":"https://en.help.roblox.com/hc/articles/212459863","isPasswordRequiredForEnablingAuthenticator":false,
     "isPasswordRequiredForEnablingEmailTwoStepVerification":false,"isUsingTwoStepWebviewComponent":true,
     "isTwoStepEnabledRequiredForEmailPasswordRequirement":true,"isTwoStepEnabledRequiredForAuthenticatorPasswordRequirement":false,
     "isSingleMethodEnforcementEnabled":true,"isSmsTwoStepVerificationAvailable":false,"isSecurityKeyTwoStepVerificationAvailable":false,
     "isAuthenticatorWithVerifiedPhoneEnabled":false,"isPasswordRequiredForEnablingSecurityKey":false,"isPasswordRequiredForEnablingSms2SV":false,
     "isPasswordRequiredForChangingRecoveryCodes":false,"isPasswordRequiredForDisablingAuthenticator":false,
     "isPasswordRequiredForDisablingEmailTwoStepVerification":false,"isPasswordRequiredForDisablingSms2SV":false,
     "isRecoveryCodeGenerationForAuthenticatorSetupEnabled":true,"isSecurityKeyOnAllPlatformsEnabled":false,"receiveWarningsOnDisableTwoStep":false,
     "isAndroidSecurityKeyEnabled":false,"isSettingsTabRedesignEnabled":true,"twoStepCopyTextEnrollmentStatus":1,"isEppUIEnabled":false,
     "isEppRecoveryCodesEnabled":false,"maskedUserEmail":"","isUserU13":false,"isDelayedUiEnabled":true,"is2svRecoveryEnabled":true}
    """)!.AsObject();

    [HttpGet("/_h/twostepverification/v1/metadata")]
    public IActionResult GetMetadata() => Content(Metadata.ToJsonString(), "application/json");

    async Task Ensure() => await db.Database.ExecuteSqlRawAsync(
        "CREATE TABLE IF NOT EXISTS two_step_configs (\"UserId\" bigint PRIMARY KEY, \"EnabledAt\" timestamptz NOT NULL DEFAULT now())");

    public static async Task<bool> IsEnabled(AppDb db, long userId)
    {
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS two_step_configs (\"UserId\" bigint PRIMARY KEY, \"EnabledAt\" timestamptz NOT NULL DEFAULT now())");
        return await db.Database.SqlQuery<long>($"SELECT \"UserId\" AS \"Value\" FROM two_step_configs WHERE \"UserId\" = {userId}").AnyAsync();
    }

    /// <summary>The user's own session, or the challenge a login is waiting on (the challenge id is the only proof a not-yet-signed-in login has).</summary>
    void Authorize(long userId, string? challengeId)
    {
        if (HttpContext.CurrentUserOrNull() is { } me) { if (me.Id != userId) throw ApiException.Forbidden(0, "Forbidden."); return; }
        if (TwoStepChallenges.Find(challengeId, userId, clock.GetUtcNow().UtcDateTime) is null) throw ApiException.Unauthorized();
    }

    [HttpGet("/_h/twostepverification/v1/users/{userId:long}/configuration")]
    public async Task<object> Configuration(long userId, [FromQuery] string? challengeId)
    {
        Authorize(userId, challengeId);
        var enabled = await IsEnabled(db, userId);
        return enabled
            ? new { primaryMediaType = (string?)"Email", methods = new[] { new { mediaType = "Email", enabled = true, updated = (DateTime?)DateTime.UtcNow } } }
            : new { primaryMediaType = (string?)null, methods = Array.Empty<object>() };
    }

    public record ChallengeBody(string? ChallengeId, string? ActionType, string? Code);

    async Task<string?> DiscordOf(long userId) =>
        await db.EconomyAccounts.AsNoTracking().Where(a => a.UserId == userId).Select(a => a.DiscordId).FirstOrDefaultAsync();

    /// <summary>The login's code step: DMs a six-digit code to the account's linked Discord (the "send code" button of the Email method).</summary>
    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/challenges/email/send-code")]
    public async Task<object> SendCode(long userId, ChallengeBody req)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var c = TwoStepChallenges.Find(req.ChallengeId, userId, now) ?? throw ApiException.BadRequest(1, "This sign-in expired. Start again.");
        if (c.CodeSent is { } last && now - last < TimeSpan.FromSeconds(30)) throw new ApiException(429, 4, "Wait a moment before asking for another code.");
        if (c.Sends >= 5) throw new ApiException(429, 4, "Too many codes requested. Start again later.");
        var discord = await DiscordOf(userId) ?? throw ApiException.BadRequest(2, "No Discord account is linked.");
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        if (!await dm.Send(discord, "Your Ryzon sign-in code", $"**{code}**\n\nEnter it to finish signing in. It expires in 10 minutes. If this was not you, change your password and do not share the code with anyone.")) throw ApiException.BadRequest(5, "Could not send the code to Discord.");
        c.SetCode(code, now);
        return new { };
    }

    /// <summary>Checks the code; a correct one yields the verification token the sign-in then carries.</summary>
    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/challenges/email/verify")]
    public object VerifyCode(long userId, ChallengeBody req)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var c = TwoStepChallenges.Find(req.ChallengeId, userId, now) ?? throw ApiException.BadRequest(1, "This sign-in expired. Start again.");
        return new { verificationToken = c.Check(req.Code, now) ?? throw ApiException.BadRequest(3, "That code is not right.") };
    }

    /// <summary>Roblox's generic challenge hand-off (apis.roblox.com/challenge/v1/continue): the page posts what the challenge produced and
    /// retries the blocked request with it. For twostepverification the metadata must carry the verification token verify returned.</summary>
    public record ContinueBody(string? ChallengeId, string? ChallengeMetadata, string? ChallengeType);

    [HttpPost("/_h/apis/challenge/v1/continue")]
    public object Continue(ContinueBody req)
    {
        var id = req.ChallengeId;
        if (!string.Equals(req.ChallengeType, "twostepverification", StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(1, "Unsupported challenge.");
        var meta = TwoStepChallenges.ParseMetadata(req.ChallengeMetadata);
        if (!TwoStepChallenges.TokenMatches(id, meta?.Token, clock.GetUtcNow().UtcDateTime, consume: false)) throw ApiException.BadRequest(3, "The verification is not valid.");
        return new { challengeId = id, challengeMetadata = req.ChallengeMetadata, challengeType = "twostepverification" };
    }

    [HttpGet("/_h/twostepverification/v1/users/{userId:long}/recovery-codes")]
    public object RecoveryCodes(long userId)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != userId) throw ApiException.Forbidden(0, "Forbidden.");
        return new { activeCount = 0, created = (DateTime?)null };
    }

    // the Email slot of the card: enable / disable switch Discord verification on and off
    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/configuration/email/enable")]
    public async Task<object> EnableEmail(long userId)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != userId) throw ApiException.Forbidden(0, "Forbidden.");
        await Ensure();
        // switching it on must not lock the owner out: the bot has to be able to reach their Discord DMs right now
        var discord = await DiscordOf(userId) ?? throw ApiException.BadRequest(2, "Link your Discord account first (Settings > Connections).");
        if (!await dm.Send(discord, "Two-step verification is on", "Ryzon will DM you a code when you sign in. If you did not turn this on, change your password now.")) throw ApiException.BadRequest(5, "Ryzon could not message your Discord. Allow direct messages from server members, then try again.");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO two_step_configs (\"UserId\") VALUES ({userId}) ON CONFLICT DO NOTHING");
        return new { };
    }

    [HttpPost("/_h/twostepverification/v1/users/{userId:long}/configuration/email/disable")]
    public async Task<object> DisableEmail(long userId)
    {
        var me = HttpContext.RequireUser();
        if (me.Id != userId) throw ApiException.Forbidden(0, "Forbidden.");
        await Ensure();
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM two_step_configs WHERE \"UserId\" = {userId}");
        return new { };
    }
}


/// <summary>Sign-ins waiting on a Discord code. In memory, ten minutes, one verification token per challenge, used once.</summary>
public static class TwoStepChallenges
{
    public sealed class Entry
    {
        public required string Id { get; init; }
        public required long UserId { get; init; }
        public required DateTime Expires { get; init; }
        string? _codeHash; DateTime _codeExpires; int _tries;
        public DateTime? CodeSent { get; private set; }
        public int Sends { get; private set; }
        public string? Token { get; private set; }
        public bool Used { get; set; }

        public void SetCode(string code, DateTime now) { _codeHash = Hash(code); _codeExpires = now.AddMinutes(10); _tries = 0; CodeSent = now; Sends++; }

        /// <summary>The verification token when the code is right (five tries per code), else null.</summary>
        public string? Check(string? code, DateTime now)
        {
            if (_codeHash is null || _codeExpires < now || ++_tries > 5) { _codeHash = null; return null; }
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Hash((code ?? "").Trim())), Encoding.UTF8.GetBytes(_codeHash))) return null;
            _codeHash = null;
            return Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        }
        static string Hash(string c) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(c)));
    }

    static readonly ConcurrentDictionary<string, Entry> All = new();

    public static Entry Start(long userId, DateTime now)
    {
        foreach (var k in All.Where(p => p.Value.Expires < now).Select(p => p.Key).ToList()) All.TryRemove(k, out _);
        var e = new Entry { Id = Guid.NewGuid().ToString(), UserId = userId, Expires = now.AddMinutes(10) };
        All[e.Id] = e;
        return e;
    }

    public static Entry? Find(string? id, long userId, DateTime now) =>
        id is not null && All.TryGetValue(id, out var e) && e.UserId == userId && e.Expires >= now && !e.Used ? e : null;

    public static bool Exists(string? id, DateTime now) => id is not null && All.TryGetValue(id, out var e) && e.Expires >= now && !e.Used;

    public sealed record Meta(string? Token, string? ChallengeId);

    /// <summary>The metadata the page sends back: JSON, or base64 of it (the header form).</summary>
    public static Meta? ParseMetadata(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        try
        {
            var text = raw.TrimStart().StartsWith('{') ? raw : Encoding.UTF8.GetString(Convert.FromBase64String(raw));
            using var d = JsonDocument.Parse(text);
            string? Get(string n) => d.RootElement.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return new Meta(Get("verificationToken"), Get("challengeId"));
        }
        catch (Exception e) when (e is FormatException or JsonException) { return null; }
    }

    public static bool TokenMatches(string? id, string? token, DateTime now, bool consume)
    {
        if (id is null || token is null || !All.TryGetValue(id, out var e) || e.Expires < now || e.Used || e.Token is null) return false;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(e.Token), Encoding.UTF8.GetBytes(token))) return false;
        if (consume) e.Used = true;
        return true;
    }

    /// <summary>The retried sign-in: its rblx-challenge headers must carry a verified, unused token for this user. Consumed on success.</summary>
    public static bool Redeem(HttpRequest request, long userId, DateTime now)
    {
        var id = request.Headers["rblx-challenge-id"].ToString();
        if (!string.Equals(request.Headers["rblx-challenge-type"].ToString(), "twostepverification", StringComparison.OrdinalIgnoreCase)) return false;
        var meta = ParseMetadata(request.Headers["rblx-challenge-metadata"].ToString());
        return Find(id, userId, now) is not null && TokenMatches(id, meta?.Token, now, consume: true);
    }

    /// <summary>Roblox's challenge header set for a sign-in that must pass two-step verification first.</summary>
    public static void Headers(HttpResponse response, Entry e)
    {
        var metadata = JsonSerializer.Serialize(new { userId = e.UserId.ToString(), challengeId = e.Id, shouldShowRememberDeviceCheckbox = false, actionType = "Login" });
        response.Headers["rblx-challenge-id"] = e.Id;
        response.Headers["rblx-challenge-type"] = "twostepverification";
        response.Headers["rblx-challenge-metadata"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(metadata));
    }
}
