using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class VoiceController(AppDb db, IConfiguration config) : ControllerBase
{
    [HttpGet("/_h/voice/v1/settings")]
    public async Task<object> Settings()
    {
        var me = HttpContext.RequireUser();
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == me.Id);
        var native = config.GetValue("Voice:NativeEnabled", false);
        bool eligible = native && !user.IsUnder13, optedIn = VoicePermissions.OptedIn(user.Settings);
        // The shape the client's VoiceChatService and the CoreGui voice UI read (isVoiceEnabled, isVerifiedForVoice, ...).
        return new
        {
            isVoiceEnabled = eligible && optedIn,
            isUserOptIn = optedIn && !user.IsUnder13,
            isUserEligible = eligible,
            isBanned = false,
            banReason = 0,
            bannedUntil = (object?)null,
            canVerifyAgeForVoice = false,
            canVerifyPhoneForVoice = false,
            isVerifiedForVoice = eligible,
            denialReason = eligible ? 0 : user.IsUnder13 ? 2 : 4,
            isOptInDisabled = !eligible,
            hasEverOptedAllVoiceIn = optedIn,
            isAvatarVideoEnabled = false,
            isAvatarVideoEligible = false,
            isAvatarVideoOptIn = false,
            isAvatarVideoOptInDisabled = true,
            isPremiumVoiceEnabled = false,
            joinVoiceDetails = (object?)null,
        };
    }

    // the player's own consent to voice chat, as the client asks for and records it
    public record OptIn(bool IsUserOptIn);

    [HttpGet("/_h/voice/v1/settings/user-opt-in")]
    public async Task<object> GetOptIn()
    {
        var me = HttpContext.RequireUser();
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == me.Id);
        return new { isUserOptIn = VoicePermissions.Enabled(user.IsUnder13, user.Settings, true) };
    }

    [HttpPost("/_h/voice/v1/settings/user-opt-in")]
    public async Task<object> SetOptIn([FromBody] OptIn request)
    {
        var me = HttpContext.RequireUser();
        var user = await db.Users.FirstAsync(u => u.Id == me.Id);
        var stored = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(user.Settings) ? "{}" : user.Settings)!.AsObject();
        stored["voiceChatOptIn"] = request.IsUserOptIn && !user.IsUnder13;
        user.Settings = stored.ToJsonString();
        await db.SaveChangesAsync();
        return new { isUserOptIn = request.IsUserOptIn && !user.IsUnder13 };
    }
}
