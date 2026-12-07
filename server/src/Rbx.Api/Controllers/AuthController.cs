using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Controllers;


public record SignupRequest([Required] string Username, [Required, MaxLength(200)] string Password, [Required] string Birthday, string? InviteKey = null, string? TurnstileToken = null);
public record UsernameCheck(string? Username, string? Birthday, string? Context);
public record PasswordCheck(string? Username, string? Password);
public record LoginRequest([Required] string Ctype, [Required, MaxLength(50)] string Cvalue, [Required, MaxLength(200)] string Password, string? TurnstileToken = null);

[ApiController]
public partial class AuthController(AppDb db, SessionService sessions, IPasswordHasher<User> hasher, LoginLimiter limiter, TimeProvider clock, Turnstile turnstile) : ControllerBase
{
    [GeneratedRegex("^[A-Za-z0-9_]{3,20}$")] private static partial Regex UsernameChars();

    
    bool IsNativeClient() => Request.Headers.UserAgent.ToString().StartsWith("Roblox/", StringComparison.OrdinalIgnoreCase);

    private async Task RequireHuman(string? token)
    {
        if (!await turnstile.VerifyAsync(token, HttpContext.Connection.RemoteIpAddress?.ToString()))
            throw ApiException.BadRequest(9, "Please complete the verification challenge.");
    }

    public static bool ValidUsername(string u) =>
        UsernameChars().IsMatch(u) && !u.StartsWith('_') && !u.EndsWith('_') && u.Count(c => c == '_') <= 1;

    public static int AgeOn(DateOnly birth, DateOnly today)
    {
        var age = today.Year - birth.Year;
        if (today < birth.AddYears(age)) age--;
        return age;
    }

    
    public static DateOnly? ParseBirthday(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateOnly.TryParseExact(s, "yyyy-MM-dd", out var d)) return d;
        if (!DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var t)) return null;
        var u = t.UtcDateTime; return DateOnly.FromDateTime(u.Hour >= 12 ? u.Date.AddDays(1) : u.Date);
    }

    
    
    [HttpPost("/v1/signup")]
    [HttpPost("/_h/auth/v2/signup")]
    public async Task<object> Signup(SignupRequest req)
    {
        await RequireHuman(req.TurnstileToken);
        if (!ValidUsername(req.Username)) throw ApiException.BadRequest(5, "Username is not valid.");
        if (req.Password.Length < 8) throw ApiException.BadRequest(7, "Password must be at least 8 characters.");
        if (string.Equals(req.Password, req.Username, StringComparison.OrdinalIgnoreCase)) throw ApiException.BadRequest(8, "Password cannot match username.");
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (ParseBirthday(req.Birthday) is not { } birth || birth > today || AgeOn(birth, today) > 120) throw ApiException.BadRequest(4, "Birthday is not valid.");
        var now = clock.GetUtcNow().UtcDateTime;
        var discord = Site.DiscordToken.Read(HttpContext.RequestServices.GetRequiredService<IConfiguration>(), HttpContext);
        if (discord is not { Tester: true }) throw ApiException.BadRequest(10, "Sign-ups are limited to members with the Tester role in the Ryzon Discord. Verify with Discord first.");
        if (await db.Users.AnyAsync(u => u.Username == req.Username)) throw ApiException.BadRequest(6, "Username already taken.");
        if (await db.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM economy_accounts WHERE "DiscordId" = {discord.DiscordId}""").AnyAsync()) throw ApiException.BadRequest(11, "This Discord account is already linked to a Ryzon account.");

        await using var signupTransaction = await db.Database.BeginTransactionAsync();
        var user = new User { Username = req.Username, DisplayName = req.Username, Birthdate = birth, IsUnder13 = AgeOn(birth, today) < 13 };
        user.PasswordHash = hasher.HashPassword(user, req.Password);
        db.Users.Add(user);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { throw ApiException.BadRequest(6, "Username already taken."); } 
        await Site.StarterAvatar.CreateAsync(db, user.Id);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO economy_accounts ("UserId", "DiscordId", "DiscordMember", "DiscordBooster", "DiscordVerifiedAt")
            VALUES ({user.Id}, {discord.DiscordId}, true, {discord.Booster}, {now})
            ON CONFLICT ("UserId") DO UPDATE SET "DiscordId" = EXCLUDED."DiscordId", "DiscordMember" = true,
              "DiscordBooster" = EXCLUDED."DiscordBooster", "DiscordVerifiedAt" = EXCLUDED."DiscordVerifiedAt";
            """);
        Site.DiscordToken.Clear(HttpContext);
        Site.MessagesController.Send(db, user.Id, Site.MessagesController.WelcomeSubject, Site.MessagesController.WelcomeBody);
        await db.SaveChangesAsync();
        await signupTransaction.CommitAsync();
        Site.SignupAnnouncer.Announce(HttpContext.RequestServices, user.Id);
        await StartSession(user.Id);
        return new { userId = user.Id, starterPlaceId = 0, returnUrl = "/home?nu=true" };
    }

    
    [HttpPost("/_h/auth/v1/usernames/validate")]
    public async Task<object> ValidateUsername(UsernameCheck req)
    {
        var u = req.Username ?? "";
        if (!ValidUsername(u)) return new { code = 2, message = "Username not appropriate for Roblox" };
        if (await db.Users.AnyAsync(x => x.Username == u)) return new { code = 1, message = "Username is already in use" };
        return new { code = 0, message = "Username is valid" };
    }

    
    [HttpPost("/_h/auth/v2/passwords/validate")]
    public object ValidatePassword(PasswordCheck req)
    {
        var p = req.Password ?? "";
        if (p.Length < 8 || string.Equals(p, req.Username, StringComparison.OrdinalIgnoreCase)) return new { code = 5, message = "Password is too simple." };
        return new { code = 0, message = "Password is valid" };
    }

    
    [HttpGet("/_h/auth/v2/metadata")]
    public IActionResult SignupMetadata() => Content(@"{""isUpdateUsernameEnabled"":true,""ftuxAvatarAssetMap"":null,""IsEmailUpsellAtLogoutEnabled"":true,""ShouldFetchEmailUpsellIXPValuesAtLogout"":true,""IsAccountRecoveryPromptEnabled"":true,""IsContactMethodRequiredAtSignup"":false,""IsUserAgreementsSignupIntegrationEnabled"":true,""IsPasswordRequiredForUsernameChange"":false,""IsPasskeyFeatureEnabled"":false,""IsAltBrowserTracker"":false,""IsLoginRedirectPageEnabled"":true}", "application/json"); // Roblox's own answer, PascalCase keys included

    [HttpPost("/v2/login")]
    [HttpPost("/_h/auth/v2/login")]
    public async Task<object> Login(LoginRequest req)
    {
        // quick login: a code another signed-in device approved (Site/ClientAuthController), the code's private key as the password
        if (req.Ctype == "AuthToken")
        {
            if (Site.LoginCodes.Redeem(req.Cvalue, req.Password, clock.GetUtcNow().UtcDateTime) is not long codeUser
                || await db.Users.FindAsync(codeUser) is not { } linked)
                throw ApiException.Forbidden(1, "This login code is invalid or has expired.");
            await StartSession(linked.Id);
            return new { user = new { id = linked.Id, name = linked.Username, displayName = linked.DisplayName }, twoStepVerificationData = (object?)null, identityVerificationLoginTicket = (string?)null, isBanned = false, accountBlob = (string?)null };
        }
        if (req.Ctype != "Username") throw ApiException.BadRequest(0, "Unsupported credential type.");
        // The desktop/mobile app has no way to solve the website's Turnstile widget, so its sign-in skips the challenge; the per-username
        // attempt limiter below still applies to it.
        // the retry that carries a two-step challenge issued after the first (human-checked) attempt does not present a second one: a Turnstile token works once
        var resumed = Site.TwoStepChallenges.Exists(Request.Headers["rblx-challenge-id"].ToString(), clock.GetUtcNow().UtcDateTime);
        if (!resumed && !(string.IsNullOrEmpty(req.TurnstileToken) && IsNativeClient())) await RequireHuman(req.TurnstileToken);
        if (limiter.Blocked(req.Cvalue)) throw new ApiException(429, 0, "Too many attempts. Please wait a bit.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Username == req.Cvalue);
        if (user is null || hasher.VerifyHashedPassword(user, user.PasswordHash, req.Password) == PasswordVerificationResult.Failed)
        {
            limiter.Fail(req.Cvalue);
            throw ApiException.Forbidden(1, "Incorrect username or password. Please try again.");
        }
        limiter.Reset(req.Cvalue);
        // two-step verification (a code by Discord DM): the website's sign-in gets Roblox's generic challenge and retries with the result;
        // an app that cannot show the challenge must sign in with a Quick Login code, which the owner approves on the website.
        if (await Site.TwoStepController.IsEnabled(db, user.Id) && !Site.TwoStepChallenges.Redeem(Request, user.Id, clock.GetUtcNow().UtcDateTime))
        {
            if (IsNativeClient()) throw ApiException.Forbidden(2, "This account uses two-step verification. Sign in with Quick Login: show the code in the app and approve it on the website under Settings.");
            Site.TwoStepChallenges.Headers(Response, Site.TwoStepChallenges.Start(user.Id, clock.GetUtcNow().UtcDateTime));
            throw ApiException.Forbidden(0, "Challenge is required to authorize the request");
        }
        await StartSession(user.Id);
        // same fields as Roblox's login answer; the desktop app reads isBanned / twoStepVerificationData, so they must exist
        return new { user = new { id = user.Id, name = user.Username, displayName = user.DisplayName }, twoStepVerificationData = (object?)null, identityVerificationLoginTicket = (string?)null, isBanned = false, accountBlob = (string?)null };
    }

    [AllowModeratedAccount]
    [HttpPost("/v2/logout")]
    [HttpPost("/_h/auth/v2/logout")]
    public async Task<object> Logout()
    {
        if (HttpContext.CurrentUserOrNull() is { } u) await sessions.EndAsync(u.TokenHash);
        Response.Cookies.Delete(SessionService.CookieName, CookieOptions(null));
        if (ClientCookieDomain() is { } domain) Response.Cookies.Delete(SessionService.ClientCookieName, ClientCookieOptions(domain, null));
        return new { };
    }

    
    
    
    
    [HttpPost("/_h/auth/v1/authentication-ticket/")] 
    public object AuthenticationTicket()
    {
        var me = HttpContext.RequireUser();
        Response.Headers["RBX-Authentication-Ticket"] = LaunchTickets.Issue(me, clock.GetUtcNow().UtcDateTime);
        return new { };
    }

    public record RedeemRequest(string? AuthenticationTicket);

    
    
    [HttpPost("/_h/auth/v1/authentication-ticket/redeem")]
    public async Task<object> RedeemTicket(RedeemRequest req)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (LaunchTickets.Redeem(req.AuthenticationTicket, now) is not { } ticket
            || !await db.Sessions.AnyAsync(x => x.TokenHash == ticket.Session && x.UserId == ticket.UserId && x.ExpiresAt > now))
            throw ApiException.Forbidden(1, "Invalid authentication ticket.");
        if (await AccountModeration.Pending(db, ticket.UserId, now).AnyAsync())
            throw ApiException.Forbidden(3, "The account is restricted.");
        await StartSession(ticket.UserId);
        return new { };
    }

    
    [HttpGet("/v1/users/authenticated")]
    [HttpGet("/_h/users/v1/users/authenticated")]
    public async Task<object> Authenticated()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        return new { id = u.Id, name = u.Username, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge, robux = u.Robux };
    }

    
    
    [HttpGet("/_h/users/v1/users/authenticated/app-launch-info")]
    public async Task<object> AppLaunchInfo()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == me.Id);
        var premium = await db.PremiumMemberships.AnyAsync(m => m.UserId == me.Id && m.ExpiresAt > DateTime.UtcNow);
        return new
        {
            id = u.Id, name = u.Username, displayName = u.DisplayName, hasVerifiedBadge = u.HasVerifiedBadge,
            ageBracket = u.IsUnder13 ? 1 : 0, countryCode = "US", isPremium = premium,
        };
    }

    [HttpGet("/_h/users/v1/users/authenticated/roles")]
    public object Roles() { HttpContext.RequireUser(); return new { roles = Array.Empty<string>() }; }

    async Task StartSession(long userId)
    {
        var (token, s) = await sessions.CreateAsync(userId);
        Response.Cookies.Append(SessionService.CookieName, token, CookieOptions(s.ExpiresAt));
        
        if (ClientCookieDomain() is { } domain)
            Response.Cookies.Append(SessionService.ClientCookieName, token, ClientCookieOptions(domain, s.ExpiresAt));
        Response.Headers["x-csrf-token"] = s.Csrf;
    }

    
    string? ClientCookieDomain()
    {
        var cfg = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var host = Request.Host.Host;
        var domain = (cfg["Site:Domains"] ?? cfg["Site:Domain"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(d => host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
        if (domain is null) return null;
        return host[..^(domain.Length + 1)].ToLowerInvariant() is "www" or "admin" ? null : domain;
    }

    static CookieOptions ClientCookieOptions(string domain, DateTime? expires) => new()
    {
        Domain = domain, HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = expires, Secure = true,
    };

    string? SessionCookieDomain()
    {
        var cfg = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        var host = HttpContext.Request.Host.Host;
        var domains = (cfg["Site:Domains"] ?? cfg["Site:Domain"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var d in domains)
            if (host.Equals(d, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase)) return "." + d;
        return null;
    }

    CookieOptions CookieOptions(DateTime? expires) => new()
    {
        Domain = SessionCookieDomain(), HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", Expires = expires,
        Secure = HttpContext.RequestServices.GetRequiredService<IConfiguration>().GetValue("Cookies:Secure", false),
    };
}
