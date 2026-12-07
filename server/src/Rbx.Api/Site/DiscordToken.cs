using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Rbx.Api.Site;

public record DiscordIdentity(string DiscordId, bool Member, bool Booster, bool Tester, DateTime Expires);

public static class DiscordToken
{
    public const string Cookie = "ryzon_discord_verified";

    static string Key(IConfiguration cfg) => cfg["Discord:BotApiSecret"] ?? "ryzon-discord-state";

    static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/').PadRight((value.Length + 3) / 4 * 4, '=')));
    static string Sign(IConfiguration cfg, string payload) => Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Key(cfg)), Encoding.UTF8.GetBytes(payload)));

    public static string Seal(IConfiguration cfg, DiscordIdentity identity)
    {
        var json = JsonSerializer.Serialize(identity);
        return Encode(json) + "." + Sign(cfg, json);
    }

    public static DiscordIdentity? Read(IConfiguration cfg, HttpContext ctx)
    {
        var cookie = ctx.Request.Cookies[Cookie];
        if (string.IsNullOrEmpty(cookie)) return null;
        var parts = cookie.Split('.', 2);
        if (parts.Length != 2) return null;
        var json = Decode(parts[0]);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(cfg, json)), Encoding.UTF8.GetBytes(parts[1]))) return null;
        var identity = JsonSerializer.Deserialize<DiscordIdentity>(json);
        return identity != null && identity.Expires > DateTime.UtcNow ? identity : null;
    }

    public static void Clear(HttpContext ctx) =>
        ctx.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/", HttpOnly = true, SameSite = SameSiteMode.Lax });
}
