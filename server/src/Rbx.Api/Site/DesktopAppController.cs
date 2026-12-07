using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

/// <summary>
/// Calls the desktop app, the 2026 pages and the 0.712 CoreScripts make that had no handler (they answered
/// "Not implemented", which left empty panels). Shapes follow what the callers read.
/// </summary>
[ApiController]
public class DesktopAppController(AppDb db) : ControllerBase
{
    // ---- inventory: does this user own the item (catalog "owned" state, in-game Inspect and Buy) -------------------

    [HttpGet("/_h/inventory/v1/users/{userId:long}/items/{itemType}/{itemId:long}")]
    public async Task<object> OwnedItem(long userId, string itemType, long itemId)
    {
        var bundle = itemType.Equals("Bundle", StringComparison.OrdinalIgnoreCase) || itemType == "2";
        var rows = await db.UserAssets.AsNoTracking()
            .Where(a => a.UserId == userId && a.CatalogItemId == itemId && (bundle ? a.Item.ItemType == ItemType.Bundle : a.Item.ItemType != ItemType.Bundle))
            .OrderBy(a => a.Id).Take(100)
            .Select(a => new { type = bundle ? "Bundle" : "Asset", id = a.CatalogItemId, name = a.Item.Name, instanceId = a.Id })
            .ToListAsync();
        return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = rows };
    }

    // ---- groups v2: the groups a user is in, with their role ----------------------------------------------------------

    [HttpGet("/_h/groups/v2/users/{userId:long}/groups/roles")]
    public async Task<object> UserGroupRoles(long userId)
    {
        var primary = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.PrimaryGroupId).FirstOrDefaultAsync();
        var data = await db.GroupMembers.AsNoTracking().Where(m => m.UserId == userId)
            .Join(db.Groups, m => m.GroupId, g => g.Id, (m, g) => new { g, m.Role })
            .OrderBy(x => x.g.Name)
            .Select(x => new
            {
                group = new
                {
                    id = x.g.Id, name = x.g.Name, description = x.g.Description,
                    owner = new { userId = x.g.OwnerId, hasVerifiedBadge = x.g.Owner.HasVerifiedBadge, username = x.g.Owner.Username, displayName = x.g.Owner.DisplayName },
                    memberCount = db.GroupMembers.Count(mm => mm.GroupId == x.g.Id),
                    hasVerifiedBadge = x.g.HasVerifiedBadge, isBuildersClubOnly = false, publicEntryAllowed = true,
                },
                role = new { id = x.Role.Id, name = x.Role.Name, rank = x.Role.Rank },
                isPrimaryGroup = x.g.Id == primary,
            })
            .ToListAsync();
        return new { data };
    }

    // ---- profile platform: names for many users at once (chat, friends, people lists) --------------------------------

    public record ProfilesBatchRequest(long[]? UserIds, string[]? Fields);

    [HttpPost("/_h/apis/profile-platform-api/v1/profiles/batch/get")]
    public async Task<object> ProfilesBatch([FromBody] ProfilesBatchRequest request)
    {
        var ids = (request.UserIds ?? []).Distinct().Take(200).ToList();
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.Username, u.DisplayName, u.HasVerifiedBadge }).ToListAsync();
        return new
        {
            profileDetails = users.Select(u => new
            {
                userId = u.Id,
                names = new
                {
                    combinedName = string.IsNullOrEmpty(u.DisplayName) ? u.Username : u.DisplayName,
                    displayName = string.IsNullOrEmpty(u.DisplayName) ? u.Username : u.DisplayName,
                    username = u.Username, alias = (string?)null, contactName = (string?)null, platformName = (string?)null,
                },
                isVerified = u.HasVerifiedBadge,
            }),
        };
    }

    // ---- looks (saved avatar looks); none are stored yet, so an empty, well-formed page ----------------------------

    [HttpGet("/_h/apis/look-api/v1/users/{userId:long}/looks/{kind}")]
    public object Looks(long userId, string kind) => new { data = Array.Empty<object>(), previousCursor = (string?)null, nextCursor = (string?)null };

    // ---- in-experience language switcher (Settings > Language): our experiences are authored in English ------------

    [HttpGet("/_h/gameinternationalization/v1/supported-languages/games/{universeId:long}/in-experience-language-selection")]
    public object ExperienceLanguages(long universeId) => new { data = new[] { new { name = "English", languageCode = "en" } } };

    // ---- notification preference pages ---------------------------------------------------------------------------

    [HttpGet("/_h/notifications/v2/notifications/experience-preferences")]
    public object ExperiencePreferences() => new { experiencePreferences = Array.Empty<object>(), nextCursor = (string?)null };

    [HttpGet("/_h/notifications/v2/notifications/grouped-notification-preferences")]
    public object GroupedPreferences() => new { groupedPreferences = Array.Empty<object>() };

    [HttpGet("/_h/notifications/v2/notifications/group-shout-preferences")]
    public object GroupShoutPreferences() => new { groupShoutPreferences = Array.Empty<object>(), nextCursor = (string?)null };

    // ---- abuse reporting: no remote overrides; the client uses its built-in report flow ----------------------------

    [HttpGet("/_h/apis/abuse-reporting/v1/dynamic-config")]
    public object AbuseReportingConfig() => new { };

    // ---- share links (Share button in the menu and on pages): a link straight to the page -------------------------

    public record ShareLinkRequest(string? LinkType, string? Data);

    [HttpPost("/_h/apis/sharelinks/v1/get-or-create-link")]
    public object ShareLink([FromBody] ShareLinkRequest request)
    {
        JsonNode? data = null;
        try { data = string.IsNullOrEmpty(request.Data) ? null : JsonNode.Parse(request.Data); } catch (JsonException) { }
        string? Id(string key) => data?[key] is JsonValue v && v.TryGetValue<long>(out var n) ? n.ToString()
            : data?[key] is JsonValue s && s.TryGetValue<string>(out var t) && long.TryParse(t, out _) ? t : null;
        var path = request.LinkType switch
        {
            "ExperienceDetails" or "ExperienceInvite" or "ExperienceAffiliate" when Id("universeId") is { } u => $"/games/{u}",
            "ExperienceDetails" or "ExperienceInvite" or "ExperienceAffiliate" when Id("placeId") is { } p => $"/games/{p}",
            "Profile" or "FriendInvite" when Id("userId") is { } u => $"/users/{u}/profile",
            "AvatarItemDetails" when Id("itemId") is { } i => $"/catalog/{i}",
            "Server" or "ExperienceServer" when Id("placeId") is { } p => $"/games/{p}",
            _ => "/home",
        };
        var link = $"{Request.Scheme}://{Request.Host}{path}";
        return new { linkId = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant(), shortUrl = link };
    }
}
