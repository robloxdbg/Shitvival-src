using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Site;

/// <summary>
/// Studio's sign-in (OAuth 2 / OpenID Connect, the "offline login" kind): Studio opens /oauth/v1/authorize in a browser,
/// which sends the browser straight back to Studio's own redirect_uri with a code; Studio trades the code for tokens and
/// reads /oauth/v1/userinfo. Everyone signed in this way is Studio:UserId (default 1). It is for running this machine's
/// Studio (e.g. as a local test server), so every endpoint answers requests from this machine only.
/// Tokens are ES256 JWTs signed with a key made when the website starts; /oauth/v1/certs publishes it.
/// </summary>
[ApiController]
public class StudioLoginController(AppDb db, IConfiguration config, Rbx.Api.Infrastructure.SessionService sessions) : ControllerBase
{
    static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    const string KeyId = "ryzon-studio-1";

    bool Local => !Request.Headers.ContainsKey("CF-Connecting-IP")
        && HttpContext.Connection.RemoteIpAddress is { } ip && System.Net.IPAddress.IsLoopback(ip);
    /// <summary>The site domain this request came in on (apis.rbolock.tk -> rbolock.tk): Studio expects the bare domain.</summary>
    string SiteDomain
    {
        get
        {
            var host = Request.Host.Host;
            var domains = new[] { config["Site:Domain"] }.Concat((config["Site:Aliases"] ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            return domains.FirstOrDefault(d => d is not null && (host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase))) ?? host;
        }
    }
    string Issuer => $"https://{SiteDomain}/oauth/";
    long UserId => config.GetValue<long>("Studio:UserId", 1);

    [HttpGet("/oauth/.well-known/openid-configuration")]
    [HttpGet("/_h/{service}/oauth/.well-known/openid-configuration")]
    public IActionResult Discovery()
    {
        if (!Local) return NotFound();
        var b = $"https://{SiteDomain}/oauth";
        return Ok(new
        {
            issuer = Issuer,
            authorization_endpoint = $"{b}/v1/authorize",
            token_endpoint = $"{b}/v1/token",
            introspection_endpoint = $"{b}/v1/token/introspect",
            revocation_endpoint = $"{b}/v1/token/revoke",
            resources_endpoint = $"{b}/v1/token/resources",
            userinfo_endpoint = $"{b}/v1/userinfo",
            jwks_uri = $"{b}/v1/certs",
            registration_endpoint = $"https://create.{SiteDomain}/dashboard/credentials",
            service_documentation = $"https://create.{SiteDomain}/docs/reference/cloud",
            scopes_supported = new[] { "openid", "profile", "email", "verification", "credentials", "age", "premium", "roles" },
            response_types_supported = new[] { "none", "code" },
            subject_types_supported = new[] { "public" },
            id_token_signing_alg_values_supported = new[] { "ES256" },
            claims_supported = new[] { "sub", "type", "iss", "aud", "exp", "iat", "nonce", "name", "nickname", "preferred_username", "created_at", "profile", "picture", "email", "email_verified", "verified", "age_bracket", "premium", "roles", "internal_user" },
            token_endpoint_auth_methods_supported = new[] { "client_secret_post", "client_secret_basic" },
        });
    }

    /// <summary>Signs Studio in at once: back to its redirect_uri with a code (only loopback redirect targets).</summary>
    [HttpGet("/oauth/v1/authorize")]
    [HttpGet("/_h/{service}/oauth/v1/authorize")]
    public IActionResult Authorize([FromQuery(Name = "redirect_uri")] string? redirectUri, string? state, string? nonce)
    {
        if (!Local) return NotFound();
        if (!Uri.TryCreate(redirectUri, UriKind.Absolute, out var target) || !(target.IsLoopback || target.Scheme.StartsWith("roblox", StringComparison.OrdinalIgnoreCase)))
            return BadRequest(new { error = "invalid_request", error_description = "redirect_uri must be this machine" });
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        if (!string.IsNullOrEmpty(nonce)) Nonces[code] = nonce;
        var sep = target.Query.Length > 0 ? "&" : "?";
        return Redirect($"{redirectUri}{sep}code={code}&state={Uri.EscapeDataString(state ?? "")}");
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Nonces = new();

    [HttpPost("/oauth/v1/token")]
    [HttpPost("/_h/{service}/oauth/v1/token")]
    public async Task<IActionResult> Token()
    {
        if (!Local) return NotFound();
        var form = Request.HasFormContentType ? await Request.ReadFormAsync() : null;
        var clientId = form?["client_id"].FirstOrDefault() ?? "studio";
        var code = form?["code"].FirstOrDefault();
        var nonce = code is not null && Nonces.TryRemove(code, out var n) ? n : null;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == UserId);
        var name = user?.Username ?? "Player";
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var claims = new Dictionary<string, object?>
        {
            ["sub"] = UserId.ToString(), ["name"] = user?.DisplayName ?? name, ["nickname"] = user?.DisplayName ?? name,
            ["preferred_username"] = name, ["created_at"] = 1, ["iss"] = Issuer, ["aud"] = clientId,
            ["iat"] = now, ["nbf"] = now, ["exp"] = now + 31536000, ["jti"] = Guid.NewGuid().ToString(),
        };
        if (nonce is not null) claims["nonce"] = nonce;
        var jwt = Sign(claims);
        // Studio waits for a security cookie after signing in; it is a real session of this user on the site
        if (user is not null)
        {
            var (session, _) = await sessions.CreateAsync(user.Id);
            Response.Cookies.Append(Rbx.Api.Infrastructure.SessionService.ClientCookieName, session, new CookieOptions
            {
                Domain = "." + SiteDomain, Path = "/", Secure = true, HttpOnly = true, SameSite = SameSiteMode.None,
                Expires = DateTimeOffset.UtcNow + Rbx.Api.Infrastructure.SessionService.Lifetime,
            });
        }
        return Ok(new
        {
            access_token = jwt, refresh_token = "ryzon-studio-refresh-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            token_type = "Bearer", expires_in = 31536000, id_token = jwt, scope = "age credentials openid premium profile roles",
        });
    }

    [HttpGet("/oauth/v1/userinfo")]
    [HttpGet("/_h/{service}/oauth/v1/userinfo")]
    [HttpPost("/oauth/v1/userinfo")]
    [HttpPost("/_h/{service}/oauth/v1/userinfo")]
    public async Task<IActionResult> UserInfo()
    {
        if (!Local) return NotFound();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == UserId);
        var name = user?.Username ?? "Player";
        return Ok(new
        {
            sub = UserId.ToString(), name = user?.DisplayName ?? name, nickname = user?.DisplayName ?? name, preferred_username = name,
            created_at = 1, profile = $"https://www.{config["Site:Domain"]}/users/{UserId}/profile", age_bracket = "Age13OrOver",
            premium = false, roles = Array.Empty<string>(), internal_user = false,
        });
    }

    [HttpGet("/oauth/v1/certs")]
    [HttpGet("/_h/{service}/oauth/v1/certs")]
    public IActionResult Certs()
    {
        if (!Local) return NotFound();
        var p = Key.ExportParameters(false);
        return Ok(new { keys = new[] { new { kty = "EC", crv = "P-256", kid = KeyId, use = "sig", alg = "ES256", x = B64(p.Q.X!), y = B64(p.Q.Y!) } } });
    }

    [HttpPost("/oauth/v1/token/revoke")]
    [HttpPost("/_h/{service}/oauth/v1/token/revoke")]
    public IActionResult Revoke() => Local ? Ok(new { success = true }) : NotFound();

    /// <summary>Studio's own account check after sign-in.</summary>
    [HttpGet("/_h/{service}/studio-login/v1/login")]
    [HttpPost("/_h/{service}/studio-login/v1/login")]
    [HttpGet("/studio-login/v1/login")]
    [HttpPost("/studio-login/v1/login")]
    public async Task<IActionResult> StudioAccount()
    {
        if (!Local) return NotFound();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == UserId);
        var name = user?.Username ?? "Player";
        return Ok(new
        {
            user = new { UserId, Username = name, AgeBracket = 0, Roles = Array.Empty<string>(), Email = new { value = "", isVerified = false }, IsBanned = false, DisplayName = user?.DisplayName ?? name },
            userAgreements = Array.Empty<object>(),
        });
    }

    /// <summary>What Studio needs to open (or host) a place: its experience and creator.</summary>
    [HttpGet("/_h/apis/studio-open-place/v1/openplace")]
    public async Task<IActionResult> OpenPlace(long placeId)
    {
        if (!Local) return NotFound();
        var game = await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => e.RootPlaceId == placeId);
        if (game is null) return NotFound(new { errors = new[] { new { code = 1, message = "The place does not exist." } } });
        // Studio reads these keys with their exact capitals
        return new JsonResult(new
        {
            universe = new
            {
                Id = game.Id, RootPlaceId = game.RootPlaceId, game.Name, IsArchived = false, CreatorType = game.CreatorType.ToString(),
                CreatorTargetId = game.CreatorTargetId, PrivacyType = game.IsPublic ? "Public" : "Private",
                Created = game.CreatedAt.ToString("o"), Updated = game.UpdatedAt.ToString("o"),
            },
            teamCreateEnabled = false,
            place = new { Creator = new { CreatorType = game.CreatorType.ToString(), CreatorTargetId = game.CreatorTargetId } },
        }, new JsonSerializerOptions());
    }

    /// <summary>Studio's moderation check right after sign-in.</summary>
    [HttpGet("/_h/usermoderation/v1/not-approved")]
    public IActionResult NotApproved() => Local ? Ok(new { notApproved = false }) : NotFound();

    static string Sign(Dictionary<string, object?> claims)
    {
        var head = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "ES256", kid = KeyId, typ = "JWT" }));
        var body = B64(JsonSerializer.SerializeToUtf8Bytes(claims));
        var sig = Key.SignData(Encoding.ASCII.GetBytes($"{head}.{body}"), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{head}.{body}.{B64(sig)}";
    }

    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
