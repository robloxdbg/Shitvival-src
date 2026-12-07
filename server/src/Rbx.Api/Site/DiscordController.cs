using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class DiscordController(AppDb db, SessionService sessions, IConfiguration cfg, IHttpClientFactory http, Notifications.NotificationService notes) : ControllerBase
{
    const string GuildId = "1363553262682378422";
    const string Invite = "https://discord.gg/qJT2P7JsNg";
    const string TesterRoleId = "1576407620011696279";
    const string BoosterRoleId = "1568275706084073665";
    const string StateCookie = "ryzon_discord_oauth";

    record OAuthState(string Nonce, long? UserId, DateTime Expires, string? Return = null);

    string RedirectUri => cfg["Discord:RedirectUri"] ?? "https://ryzon.wtf/auth/discord/callback";
    string Key => cfg["Discord:BotApiSecret"] ?? "ryzon-discord-state";

    bool Configured => !string.IsNullOrEmpty(cfg["Discord:ClientId"]) && !string.IsNullOrEmpty(cfg["Discord:ClientSecret"]);

    CookieOptions Cookie(DateTime? expires = null, string path = "/auth/discord") => new()
    {
        HttpOnly = true,
        Secure = cfg.GetValue("Cookies:Secure", true),
        SameSite = SameSiteMode.Lax,
        Path = path,
        Expires = expires
    };

    static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/').PadRight((value.Length + 3) / 4 * 4, '=')));
    string Sign(string payload) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Key), Encoding.UTF8.GetBytes(payload)));

    string SealState(OAuthState state)
    {
        var json = JsonSerializer.Serialize(state);
        return Encode(json) + "." + Sign(json);
    }

    OAuthState? OpenState(string? cookie)
    {
        if (string.IsNullOrEmpty(cookie)) return null;
        var parts = cookie.Split('.', 2);
        if (parts.Length != 2) return null;
        var json = Decode(parts[0]);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(json)), Encoding.UTF8.GetBytes(parts[1]))) return null;
        return JsonSerializer.Deserialize<OAuthState>(json);
    }

    static string? SafeReturn(string? r) => !string.IsNullOrEmpty(r) && r.StartsWith('/') && !r.StartsWith("//") && !r.Contains('\\') ? r : null;

    async Task EnsureProfiles() => await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS discord_profiles (\"UserId\" bigint PRIMARY KEY, \"DiscordId\" text NOT NULL, \"Username\" text NOT NULL DEFAULT '', \"DisplayName\" text NOT NULL DEFAULT '', \"Avatar\" text NULL)");

    [HttpGet("/auth/discord/me")]
    public async Task<IActionResult> Me()
    {
        Response.Headers.CacheControl = "no-store";
        var user = HttpContext.CurrentUserOrNull();
        if (user == null) return new JsonResult(new { linked = false, configured = Configured });
        await EnsureProfiles();
        var row = await db.Database.SqlQuery<ProfileRow>($"SELECT d.\"DiscordId\" AS \"DiscordId\", d.\"Username\" AS \"Username\", d.\"DisplayName\" AS \"DisplayName\", d.\"Avatar\" AS \"Avatar\" FROM discord_profiles d WHERE d.\"UserId\" = {user.Id}").FirstOrDefaultAsync();
        if (row == null)
        {
            var id = await db.Database.SqlQuery<string>($"SELECT \"DiscordId\" AS \"Value\" FROM economy_accounts WHERE \"UserId\" = {user.Id} AND \"DiscordId\" IS NOT NULL").FirstOrDefaultAsync();
            return new JsonResult(id == null ? new { linked = false, configured = Configured } : new { linked = true, configured = Configured, discordId = id, username = "", displayName = "", avatarUrl = (string?)null });
        }
        var avatar = row.Avatar != null ? $"https://cdn.discordapp.com/avatars/{row.DiscordId}/{row.Avatar}.png?size=128" : $"https://cdn.discordapp.com/embed/avatars/{(ulong.TryParse(row.DiscordId, out var n) ? (n >> 22) % 6 : 0)}.png";
        return new JsonResult(new { linked = true, configured = Configured, discordId = row.DiscordId, username = row.Username, displayName = string.IsNullOrEmpty(row.DisplayName) ? row.Username : row.DisplayName, avatarUrl = avatar });
    }
    record ProfileRow(string DiscordId, string Username, string DisplayName, string? Avatar);

    [HttpGet("/auth/discord")]
    public IActionResult Start([FromQuery(Name = "return")] string? returnUrl)
    {
        if (!Configured) throw ApiException.BadRequest(0, "Discord verification is not configured yet.");

        var state = new OAuthState(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), HttpContext.CurrentUserOrNull()?.Id, DateTime.UtcNow.AddMinutes(10), SafeReturn(returnUrl));
        Response.Cookies.Append(StateCookie, SealState(state), Cookie(state.Expires));

        var url = "https://discord.com/oauth2/authorize"
            + "?client_id=" + Uri.EscapeDataString(cfg["Discord:ClientId"]!)
            + "&response_type=code"
            + "&scope=" + Uri.EscapeDataString("identify guilds.members.read")
            + "&redirect_uri=" + Uri.EscapeDataString(RedirectUri)
            + "&state=" + state.Nonce;
        return Redirect(url);
    }

    [HttpGet("/auth/discord/callback")]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state)
    {
        var saved = OpenState(Request.Cookies[StateCookie]);
        Response.Cookies.Delete(StateCookie, Cookie());

        if (saved == null || saved.Expires < DateTime.UtcNow || saved.Nonce != state || string.IsNullOrEmpty(code))
            throw ApiException.BadRequest(1, "Discord verification expired. Please try again.");

        using var client = http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);

        using var token = await client.PostAsync("https://discord.com/api/v10/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = cfg["Discord:ClientId"]!,
            ["client_secret"] = cfg["Discord:ClientSecret"]!,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = RedirectUri
        }));
        if (!token.IsSuccessStatusCode) throw ApiException.BadRequest(2, "Discord verification could not be completed.");

        using var td = JsonDocument.Parse(await token.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new("Bearer", td.RootElement.GetProperty("access_token").GetString());

        using var identity = await client.GetAsync("https://discord.com/api/v10/users/@me");
        if (!identity.IsSuccessStatusCode) throw ApiException.BadRequest(2, "Discord identity could not be verified.");
        using var me = JsonDocument.Parse(await identity.Content.ReadAsStringAsync());
        var discordId = me.RootElement.GetProperty("id").GetString()!;

        using var member = await client.GetAsync($"https://discord.com/api/v10/users/@me/guilds/{GuildId}/member");
        if (!member.IsSuccessStatusCode) return Redirect(Invite);
        using var md = JsonDocument.Parse(await member.Content.ReadAsStringAsync());
        var roles = md.RootElement.TryGetProperty("roles", out var roleList) && roleList.ValueKind == JsonValueKind.Array
            ? roleList.EnumerateArray().Select(r => r.GetString()).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string?>();
        var booster = roles.Contains(BoosterRoleId);
        var tester = roles.Contains(TesterRoleId);

        var verified = new DiscordIdentity(discordId, true, booster, tester, DateTime.UtcNow.AddMinutes(30));
        Response.Cookies.Append(DiscordToken.Cookie, DiscordToken.Seal(cfg, verified), Cookie(verified.Expires, "/"));

        if (saved.UserId is { } userId)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({discordId}))");
            var taken = await db.Database.SqlQuery<long>($"SELECT \"UserId\" FROM economy_accounts WHERE \"DiscordId\" = {discordId}").ToListAsync();
            if (taken.Any(x => x != userId)) throw ApiException.Conflict(3, "This Discord account is already linked.");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO economy_accounts ("UserId", "DiscordId", "DiscordMember", "DiscordBooster", "DiscordVerifiedAt")
                VALUES ({userId}, {discordId}, true, {booster}, {DateTime.UtcNow})
                ON CONFLICT ("UserId") DO UPDATE SET "DiscordId" = EXCLUDED."DiscordId", "DiscordMember" = true,
                  "DiscordBooster" = EXCLUDED."DiscordBooster", "DiscordVerifiedAt" = EXCLUDED."DiscordVerifiedAt";
                """);
            await tx.CommitAsync();
            await EnsureProfiles();
            var uname = me.RootElement.TryGetProperty("username", out var un) ? un.GetString() ?? "" : "";
            var gname = me.RootElement.TryGetProperty("global_name", out var gn) && gn.ValueKind == JsonValueKind.String ? gn.GetString() ?? "" : "";
            var av = me.RootElement.TryGetProperty("avatar", out var ap) && ap.ValueKind == JsonValueKind.String ? ap.GetString() : null;
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO discord_profiles (\"UserId\", \"DiscordId\", \"Username\", \"DisplayName\", \"Avatar\") VALUES ({userId}, {discordId}, {uname}, {gname}, {av}) ON CONFLICT (\"UserId\") DO UPDATE SET \"DiscordId\" = EXCLUDED.\"DiscordId\", \"Username\" = EXCLUDED.\"Username\", \"DisplayName\" = EXCLUDED.\"DisplayName\", \"Avatar\" = EXCLUDED.\"Avatar\"");
        }

        if (saved.UserId is { } boostUser && booster) await EconomyController.AutoGrantBoostPlus(db, notes, boostUser, DateTime.UtcNow);

        if (saved.UserId is null)
        {
            var linked = await db.Database.SqlQuery<long>($"SELECT \"UserId\" FROM economy_accounts WHERE \"DiscordId\" = {discordId}").ToListAsync();
            if (linked.Count == 1)
            {
                var (sessionToken, session) = await sessions.CreateAsync(linked[0]);
                Response.Cookies.Append(SessionService.CookieName, sessionToken, new CookieOptions
                {
                    HttpOnly = true,
                    Secure = cfg.GetValue("Cookies:Secure", true),
                    SameSite = SameSiteMode.Lax,
                    Path = "/",
                    Expires = session.ExpiresAt
                });
                return Redirect("/home");
            }
        }

        if (saved.UserId != null && saved.Return != null) return Redirect(saved.Return);
        return Redirect("/?discord=verified");
    }

    [HttpGet("/auth/discord/verified")]
    public IActionResult Verified()
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        var saved = DiscordToken.Read(cfg, HttpContext);
        if (saved == null) return new JsonResult(new { verified = false });
        return new JsonResult(new { verified = true, discordId = saved.DiscordId, member = saved.Member, booster = saved.Booster, tester = saved.Tester });
    }
}
