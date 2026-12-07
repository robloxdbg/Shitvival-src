using System.Net;
using System.Globalization;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Catalog;
using Rbx.Api.Controllers;

namespace Rbx.Api.Site;







[ApiController]
public class AdminController(AppDb db, SessionService sessions, IPasswordHasher<User> hasher, IHttpClientFactory http, IConfiguration cfg, ILogger<AdminController> log,
    Rbx.Api.Infrastructure.CreatorStore store, AvatarRender avatarRender) : ControllerBase
{
    
    static string AdminDir => Path.Combine(AppContext.BaseDirectory, "Site", "admin");

    [HttpGet("/__admin/static/{file}")]
    public IActionResult Static(string file)
    {
        if (file is not ("admin.css" or "admin.js")) return NotFound();
        Response.Headers.CacheControl = "no-cache";
        return PhysicalFile(Path.Combine(AdminDir, file), file.EndsWith(".css") ? "text/css" : "text/javascript");
    }

    
    [HttpGet("/__admin")]
    [HttpGet("/__admin/{**path}")]
    public IActionResult Shell(string? path)
    {
        if (path is not null && (path.StartsWith("api/") || path.StartsWith("static/"))) return NotFound();
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Frame-Options"] = "DENY";
        return PhysicalFile(Path.Combine(AdminDir, "index.html"), "text/html; charset=utf-8");
    }

    
    // ---- Departments: which Toolbox roles may run which operation (kept in step with the "Allowed Roles" the panel shows) ----
    // A staff account holds one or more roles in its settings ("toolboxRoles"); "admins" may do everything, and an account with
    // no roles recorded (staff added before departments existed) is treated as admins so nobody is locked out.
    public static readonly string[] AllRoles = ["admins", "moderators", "account_integrity", "creator_relations", "economy", "marketplace", "comms"];

    static readonly Dictionary<string, string[]> OpRoles = new()
    {
        ["user-lookup"] = ["account_integrity"],
        ["moderate-user"] = ["moderators"],
        ["lift-moderation"] = ["moderators"],
        ["moderation-history"] = ["moderators", "account_integrity"],
        ["rename-user"] = ["moderators"],
        ["ugc-whitelist"] = ["creator_relations"],
        ["verified-badge"] = ["creator_relations"],
        ["grant-robux"] = ["economy"],
        ["plus-membership"] = ["economy"],
        ["create-redeem-codes"] = ["economy"],
        ["redeem-codes"] = ["economy"],
        ["delete-redeem-code"] = ["economy"],
        ["transactions"] = ["economy", "account_integrity"],
        ["asset-copy"] = ["marketplace"],
        ["background-copy"] = ["marketplace"],
        ["bundle-copy"] = ["marketplace"],
        ["item-lookup"] = ["marketplace", "moderators"],
        ["item-sale"] = ["marketplace"],
        ["asset-takedown"] = ["moderators"],
        ["asset-restore"] = ["moderators"],
        ["collectible-audit"] = ["economy", "marketplace"],
        ["user-assets"] = ["account_integrity"],
        ["grant-item"] = ["marketplace"],
        ["revoke-item"] = ["marketplace"],
        ["asset-transfer"] = ["economy"],
        ["universe-status"] = ["moderators"],
        ["create-badge"] = [],
        ["award-badge"] = [],
        ["badge-scrub"] = ["moderators"],
        ["send-message"] = ["comms"],
        ["user-messages"] = ["account_integrity"],
        ["group-lookup"] = ["account_integrity"],
        ["toolbox-access"] = [],
        ["audit-log"] = [],
    };

    public static HashSet<string> RolesOf(User u)
    {
        try
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(u.Settings) ? "{}" : u.Settings) is System.Text.Json.Nodes.JsonObject o && o["toolboxRoles"] is System.Text.Json.Nodes.JsonArray a)
                return a.Select(x => x?.GetValue<string>() ?? "").Where(AllRoles.Contains).ToHashSet();
        }
        catch { }
        return ["admins"];
    }

    static bool Allowed(HashSet<string> have, params string[] need) => have.Contains("admins") || need.Any(have.Contains);

    async Task<User> Admin(params string[] roles)
    {
        var me = HttpContext.CurrentUserOrNull() ?? throw ApiException.Unauthorized();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == me.Id);
        if (u is null || !u.IsAdmin) throw ApiException.Forbidden(1, "This account is not allowed to use the Safety Toolbox.");
        if (roles.Length > 0 && !Allowed(RolesOf(u), roles)) throw ApiException.Forbidden(2, "Your department is not allowed to use this tool.");
        return u;
    }

    public record LoginRequest(string Username, string Password);

    [HttpPost("/__admin/api/login")]
    public async Task<object> Login(LoginRequest req, [FromServices] LoginLimiter limiter)
    {
        if (limiter.Blocked(req.Username)) throw new ApiException(429, 2, "Too many attempts. Try again later.");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Username == req.Username);
        if (u is null || hasher.VerifyHashedPassword(u, u.PasswordHash, req.Password ?? "") == PasswordVerificationResult.Failed || !u.IsAdmin)
        {
            limiter.Fail(req.Username);
            throw ApiException.Forbidden(1, "Incorrect username or password, or this account has no Toolbox access.");
        }
        limiter.Reset(req.Username);
        var (token, s) = await sessions.CreateAsync(u.Id);
        Response.Cookies.Append(SessionService.CookieName, token, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", Expires = s.ExpiresAt, Secure = cfg.GetValue("Cookies:Secure", false),
        });
        Response.Headers["x-csrf-token"] = s.Csrf;
        await Audit(u.Id, "sign-in", "User", u.Id, "");
        return new { id = u.Id, name = u.Username };
    }

    [AllowModeratedAccount]
    [HttpPost("/__admin/api/logout")]
    public async Task<object> Logout()
    {
        if (HttpContext.CurrentUserOrNull() is { } u) await sessions.EndAsync(u.TokenHash);
        Response.Cookies.Delete(SessionService.CookieName);
        return new { };
    }

    [HttpGet("/__admin/api/me")]
    public async Task<object> Me()
    {
        var u = await Admin();
        return new { id = u.Id, name = u.Username, displayName = u.DisplayName, roles = RolesOf(u), csrf = HttpContext.CurrentUserOrNull()!.Csrf, headshot = "/api/headshot" };
    }

    
    [HttpGet("/__admin/api/headshot")]
    public async Task<IActionResult> Headshot([FromServices] AvatarRender render)
    {
        var me = await Admin();
        var url = await render.Avatar2dUrl(db, me.Id, "AvatarHeadshot", 150);
        var f = url is null ? null : await render.File(url[(url.LastIndexOf('/') + 1)..]);
        if (f is null) return NotFound();
        Response.Headers.CacheControl = "private, max-age=300";
        return File(f.Value.Body, f.Value.Type);
    }

    
    [HttpGet("/__admin/api/overview")]
    public async Task<object> Overview()
    {
        await Admin();
        var day = DateTime.UtcNow.AddDays(-1);
        return new
        {
            users = await db.Users.CountAsync(), newUsers = await db.Users.CountAsync(u => u.CreatedAt >= day),
            items = await db.CatalogItems.CountAsync(i => i.ItemType == ItemType.Asset), bundles = await db.CatalogItems.CountAsync(i => i.ItemType == ItemType.Bundle),
            takenDown = await db.CatalogItems.CountAsync(i => i.TakenDownAt != null), experiences = await db.Experiences.CountAsync(), groups = await db.Groups.CountAsync(),
            pendingReviews = await db.GroupImages.CountAsync(g => g.Status == ReviewStatus.Pending),
            activeModerations = await db.ModerationActions.CountAsync(m => m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > DateTime.UtcNow)),
            recent = await db.AdminAudit.AsNoTracking().OrderByDescending(a => a.Id).Take(15)
                .Join(db.Users, a => a.AdminUserId, u => u.Id, (a, u) => new { a.Id, admin = u.Username, a.Action, a.TargetType, a.TargetId, a.Details, a.CreatedAt }).ToListAsync(),
        };
    }

    
    // ---- UGC review queue ---------------------------------------------------------------------------------------

    [HttpGet("/__admin/api/ugc")]
    public async Task<object> UgcQueue()
    {
        await Admin("creator_relations");
        var rows = await db.UgcSubmissions.AsNoTracking().Where(x => x.Status == ReviewStatus.Pending).OrderBy(x => x.Id).Take(50).ToListAsync();
        var ids = rows.Select(r => r.UserId).Distinct().ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return new
        {
            data = rows.Select(r => new
            {
                r.Id, r.Method, r.Name, r.Description, r.SourceAssetId, r.CreatedAt, uploaderId = r.UserId, uploader = names.GetValueOrDefault(r.UserId, ""),
                assetType = r.Method == "Clothing" ? Rbx.Api.Site.AvatarController.TypeNames.GetValueOrDefault(r.AssetTypeId, "Clothing") : UgcController.TypeIds.FirstOrDefault(t => t.Value == r.AssetTypeId).Key,
                template = System.Text.Json.JsonDocument.Parse(r.TemplateJson).RootElement,
            }),
        };
    }

    // The raw asset (texture or mesh) behind a submission, so the panel can show its template instead of a render on a mannequin.
    [HttpGet("/__admin/api/ugc/{id:long}/asset/{assetId:long}")]
    public async Task<IActionResult> UgcAsset(long id, long assetId, [FromServices] Rbx.Api.Site.RobloxAssetFetch fetch, [FromServices] CreatorStore store)
    {
        await Admin("creator_relations");
        var sub = await db.UgcSubmissions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (sub is null || !sub.TemplateJson.Contains(assetId.ToString())) return NotFound();
        if (sub.Method == "Clothing")
        {
            var local = CreatorUploadController.FileOf(store, assetId);
            return System.IO.File.Exists(local) ? PhysicalFile(local, "image/png") : NotFound();
        }
        var bytes = await fetch.Get(assetId);
        return bytes is null ? NotFound() : File(bytes, Rbx.Api.Site.RobloxAssetFetch.MimeOf(bytes));
    }

    [HttpGet("/__admin/api/ugc/{id:long}/file")]
    public async Task<IActionResult> UgcFile(long id)
    {
        await Admin("creator_relations");
        var sub = await db.UgcSubmissions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (sub?.FileName is not { } f) return NotFound();
        return PhysicalFile(Path.Combine(UgcController.UgcDir(cfg), f), "application/octet-stream", sub.Name + ".rbxm");
    }

    [HttpPost("/__admin/api/ugc/{id:long}")]
    public async Task<object> UgcDecide(long id, [FromBody] JsonElement body)
    {
        var me = await Admin("creator_relations");
        var sub = await db.UgcSubmissions.FirstOrDefaultAsync(x => x.Id == id && x.Status == ReviewStatus.Pending) ?? throw new OpError("Submission not found or already reviewed.");
        var approve = body.TryGetProperty("decision", out var d) && d.GetString() == "approve";
        sub.ReviewedAt = DateTime.UtcNow; sub.ReviewedByUserId = me.Id;
        if (sub.Method == "Clothing")
        {
            // A clothing upload already has its (hidden) catalog item: approving releases it and gives it to its creator; rejecting keeps it down.
            var held = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == sub.CatalogItemId);
            if (held is not null)
            {
                if (approve)
                {
                    held.TakenDownAt = null; held.TakedownReason = "";
                    if (!await db.UserAssets.AnyAsync(a => a.UserId == sub.UserId && a.CatalogItemId == held.Id))
                        db.UserAssets.Add(new UserAsset { UserId = sub.UserId, CatalogItemId = held.Id, Acquisition = AcquisitionKind.CreatorCopy });
                }
                else held.TakedownReason = body.TryGetProperty("reason", out var cr) ? cr.GetString() ?? "Rejected" : "Rejected";
            }
            sub.Status = approve ? ReviewStatus.Approved : ReviewStatus.Rejected;
            if (!approve) sub.Reason = held?.TakedownReason ?? "";
            await db.SaveChangesAsync();
            await Audit(me.Id, approve ? "ugc-approve" : "ugc-reject", "UgcSubmission", sub.Id, sub.Name);
            return new { ok = true };
        }
        if (approve)
        {
            var item = new CatalogItem
            {
                AssetTypeId = sub.AssetTypeId, Name = sub.Name, Description = sub.Description, CreatorType = CreatorType.User, CreatorTargetId = sub.UserId,
                IsForSale = false, SourceAssetId = sub.SourceAssetId, Source = RowSource.User,
            };
            db.CatalogItems.Add(item);
            await db.SaveChangesAsync();
            sub.CatalogItemId = item.Id; sub.Status = ReviewStatus.Approved;
        }
        else
        {
            sub.Status = ReviewStatus.Rejected; sub.Reason = body.TryGetProperty("reason", out var r) ? r.GetString() ?? "" : "";
            // The submission fee is returned when an item is turned down.
            var owner = await db.Users.FirstOrDefaultAsync(x => x.Id == sub.UserId);
            if (owner is not null)
            {
                owner.Robux += UgcController.SubmissionFee;
                db.Transactions.Add(new Transaction { UserId = owner.Id, Kind = TransactionKind.Adjustment, Description = "UGC submission fee refunded: " + sub.Name, Amount = UgcController.SubmissionFee });
            }
        }
        await db.SaveChangesAsync();
        await Audit(me.Id, approve ? "ugc-approve" : "ugc-reject", "UgcSubmission", sub.Id, sub.Name);
        return new { ok = true };
    }

    [HttpGet("/__admin/api/tickets")]
    public async Task<object> Tickets()
    {
        await Admin("moderators");
        var rows = await db.GroupImages.AsNoTracking().Where(g => g.Status == ReviewStatus.Pending).OrderBy(g => g.Id).Take(50)
            .Join(db.Groups, i => i.GroupId, g => g.Id, (i, g) => new { i.Id, i.GroupId, group = g.Name, kind = i.Kind.ToString(), i.Width, i.Height, i.UploadedByUserId, i.CreatedAt })
            .ToListAsync();
        var uploaders = rows.Select(r => r.UploadedByUserId).Distinct().ToList();
        var names = await db.Users.Where(u => uploaders.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
        return new { data = rows.Select(r => new { r.Id, r.GroupId, r.group, r.kind, r.Width, r.Height, uploader = names.GetValueOrDefault(r.UploadedByUserId, ""), uploaderId = r.UploadedByUserId, r.CreatedAt }) };
    }

    
    [HttpGet("/__admin/api/tickets/{id:long}/image")]
    public async Task<IActionResult> TicketImage(long id, [FromServices] GroupImageStore store)
    {
        await Admin("moderators");
        var img = await db.GroupImages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        var f = img is null ? null : Path.Combine(store.Dir, img.FileName);
        if (f is null || !System.IO.File.Exists(f)) return NotFound();
        Response.Headers.CacheControl = "no-store";
        return PhysicalFile(f, img!.ContentType);
    }

    public record TicketDecision(string Decision, string[]? Labels);

    [HttpPost("/__admin/api/tickets/{id:long}")]
    public async Task<object> Decide(long id, TicketDecision req)
    {
        var me = await Admin("moderators");
        if (req.Decision is not ("approve" or "reject")) throw ApiException.BadRequest(1, "Decision must be approve or reject.");
        if (!await OperatorCommands.ReviewGroupImageAsync(db, id, req.Decision == "approve")) throw ApiException.BadRequest(2, "This ticket was already handled.");
        await Audit(me.Id, "asset-review", "GroupImage", id, req.Decision + (req.Labels is { Length: > 0 } l ? ": " + string.Join(", ", l.Take(30)) : ""));
        return new { ok = true };
    }

    
    [HttpGet("/__admin/api/history")]
    public async Task<object> History([FromQuery] string op)
    {
        var me = await Admin();
        return new
        {
            data = await db.AdminAudit.AsNoTracking().Where(a => a.AdminUserId == me.Id && a.Action == op).OrderByDescending(a => a.Id).Take(100)
                .Select(a => new { a.Id, a.TargetType, a.TargetId, a.Details, a.CreatedAt }).ToListAsync(),
        };
    }

    [HttpPost("/__admin/api/ops/{op}")]
    public async Task<object> Run(string op, [FromBody] JsonElement body)
    {
        var me = await Admin();
        var f = new Form(body);
        try
        {
            if (!Allowed(RolesOf(me), OpRoles.GetValueOrDefault(op, [])) ) throw new OpError("Your department is not allowed to use this tool.");
            return op switch
            {
                "user-lookup" => await UserLookup(f),
                "moderate-user" => await ModerateUser(me, f),
                "lift-moderation" => await LiftModeration(me, f),
                "moderation-history" => await ModerationHistory(f),
                "rename-user" => await RenameUser(me, f),
                "verified-badge" => await VerifiedBadge(me, f),
                "grant-robux" => await GrantRobux(me, f),
                "transactions" => await Transactions(f),
                "plus-membership" => await PlusMembership(me, f),
                "create-redeem-codes" => await CreateRedeemCodes(me, f),
                "redeem-codes" => await RedeemCodeList(f),
                "delete-redeem-code" => await DeleteRedeemCode(me, f),
                "asset-copy" => await AssetCopy(me, f),
                "background-copy" => await BackgroundCopy(me, f),
                "bundle-copy" => await BundleCopy(me, f),
                "user-assets" => await UserAssets(f),
                "grant-item" => await GrantItem(me, f),
                "revoke-item" => await RevokeItem(me, f),
                "asset-transfer" => await AssetTransfer(me, f),
                "collectible-audit" => await CollectibleAudit(f),
                "item-lookup" => await ItemLookup(f),
                "asset-takedown" => await Takedown(me, f, true),
                "asset-restore" => await Takedown(me, f, false),
                "item-sale" => await ItemSale(me, f),
                "universe-status" => await UniverseStatus(me, f),
                "create-badge" => await CreateBadge(me, f),
                "award-badge" => await AwardBadge(me, f),
                "badge-scrub" => await BadgeScrub(me, f),
                "send-message" => await SendMessage(me, f),
                "user-messages" => await UserMessages(f),
                "group-lookup" => await GroupLookup(f),
                "toolbox-access" => await ToolboxAccess(me, f),
                "ugc-whitelist" => await UgcWhitelist(me, f),
                "audit-log" => await AuditLog(f),
                _ => throw ApiException.NotFound("Unknown operation."),
            };
        }
        catch (OpError e) { return Result.Fail(e.Message); }
    }

    sealed class OpError(string m) : Exception(m);

    
    sealed class Form(JsonElement b)
    {
        public string? S(string k) => b.ValueKind == JsonValueKind.Object && b.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() is { Length: > 0 } x ? x : null : v.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ? v.ToString() : null : null;
        public string Req(string k, string label) => S(k) ?? throw new OpError(label + " is required.");
        public long? L(string k) => S(k) is { } x ? long.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : throw new OpError($"{k} must be a number.") : null;
        public long ReqL(string k, string label) => L(k) ?? throw new OpError(label + " is required.");
        public List<long> Ids(string k) => (S(k) ?? "").Split([',', ' ', '\n', '\r', '\t', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => long.TryParse(x, out var v) ? v : throw new OpError($"'{x}' is not a valid id.")).Distinct().Take(500).ToList();
        public List<long> ReqIds(string k, string label) => Ids(k) is { Count: > 0 } l ? l : throw new OpError(label + " is required.");
        public DateTime? D(string k) => S(k) is { } x ? DateTime.TryParse(x, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d : throw new OpError($"{k} is not a valid date.") : null;
    }

    sealed record Result(string status, string message, string[] columns, IEnumerable<object?[]> rows)
    {
        public static Result Ok(string message, string[]? columns = null, IEnumerable<object?[]>? rows = null) => new("success", message, columns ?? [], rows ?? []);
        public static Result Fail(string message) => new("error", message, [], []);
    }

    async Task Audit(long admin, string action, string type, long id, string details)
    {
        db.AdminAudit.Add(new AdminAuditEntry { AdminUserId = admin, Action = action, TargetType = type, TargetId = id, Details = details.Length > 2000 ? details[..2000] : details });
        await db.SaveChangesAsync();
    }

    async Task<List<User>> UsersOrFail(List<long> ids)
    {
        var users = await db.Users.Where(u => ids.Contains(u.Id)).ToListAsync();
        var missing = ids.Except(users.Select(u => u.Id)).ToList();
        if (missing.Count > 0) throw new OpError("Unknown user id(s): " + string.Join(", ", missing));
        return users;
    }

    static string When(DateTime? d) => d is null ? "" : d.Value.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    
    async Task<object> UserLookup(Form f)
    {
        var q = f.Req("query", "Search"); var by = f.S("by") ?? "username";
        IQueryable<User> users = db.Users.AsNoTracking();
        users = by switch
        {
            "id" => long.TryParse(q, out var id) ? users.Where(u => u.Id == id) : throw new OpError("User ID must be a number."),
            "displayName" => users.Where(u => EF.Functions.ILike(u.DisplayName, q.Replace("%", "") + "%")),
            _ => users.Where(u => EF.Functions.ILike(u.Username, q.Replace("%", "") + "%")),
        };
        var list = await users.OrderBy(u => u.Id).Take(100).ToListAsync();
        var ids = list.Select(u => u.Id).ToList(); var now = DateTime.UtcNow;
        var mod = await db.ModerationActions.Where(m => ids.Contains(m.UserId) && m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > now))
            .GroupBy(m => m.UserId).Select(g => new { g.Key, K = g.Max(m => m.Kind) }).ToDictionaryAsync(x => x.Key, x => x.K);
        return Result.Ok($"{list.Count} user(s) found.", ["userid", "username", "display_name", "robux", "created", "last_online", "verified", "toolbox", "status"],
            list.Select(u => new object?[] { u.Id, u.Username, u.DisplayName, u.Robux, When(u.CreatedAt), When(u.LastOnlineAt), u.HasVerifiedBadge, u.IsAdmin,
                mod.TryGetValue(u.Id, out var k) ? k == ModerationKind.Terminate ? "Terminated" : "Banned" : "Ok" }));
    }

    async Task<object> ModerateUser(User me, Form f)
    {
        var ids = f.ReqIds("userIds", "User IDs"); var users = await UsersOrFail(ids);
        if (!Enum.TryParse<ModerationKind>(f.S("kind") ?? "", out var kind) || !Enum.IsDefined(kind)) throw new OpError("Choose an action.");
        var reason = f.Req("reason", "Reason"); var days = f.L("days");
        var now = DateTime.UtcNow;
        if (kind == ModerationKind.Ban && (days is null or < 1 || days > (DateTime.MaxValue - now).Days))
            throw new OpError("Enter a valid ban length in days (1 or more).");
        if (ids.Contains(me.Id)) throw new OpError("You cannot moderate your own account.");
        await using var transaction = await db.Database.BeginTransactionAsync();
        foreach (var u in users)
        {
            db.ModerationActions.Add(new ModerationAction { UserId = u.Id, Kind = kind, Reason = reason, Note = f.S("note") ?? "", OffensiveItem = f.S("offensiveItem") ?? "",
                CreatedAt = now, EndsAt = kind == ModerationKind.Ban ? now.AddDays(days!.Value) : null });
        }
        await db.SaveChangesAsync();
        foreach (var u in users) await Audit(me.Id, "moderate-user", "User", u.Id, $"{kind}{(days is { } d && kind == ModerationKind.Ban ? $" {d}d" : "")}: {reason}");
        await transaction.CommitAsync();
        return Result.Ok($"{kind} applied to {users.Count} account(s).", ["userid", "username", "action"], users.Select(u => new object?[] { u.Id, u.Username, kind.ToString() }));
    }

    async Task<object> LiftModeration(User me, Form f)
    {
        var ids = f.ReqIds("userIds", "User IDs"); var users = await UsersOrFail(ids); var now = DateTime.UtcNow;
        var n = await db.ModerationActions.Where(m => ids.Contains(m.UserId) && m.Kind != ModerationKind.Warning && (m.EndsAt == null || m.EndsAt > now))
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.EndsAt, now).SetProperty(m => m.Acknowledged, true));
        foreach (var u in users) await Audit(me.Id, "lift-moderation", "User", u.Id, f.S("reason") ?? "");
        return Result.Ok($"Lifted {n} active moderation action(s).", ["userid", "username"], users.Select(u => new object?[] { u.Id, u.Username }));
    }

    async Task<object> ModerationHistory(Form f)
    {
        var id = f.ReqL("userId", "User ID");
        var rows = await db.ModerationActions.AsNoTracking().Where(m => m.UserId == id).OrderByDescending(m => m.Id).ToListAsync();
        return Result.Ok($"{rows.Count} moderation action(s).", ["id", "action", "reason", "note", "created", "ends", "acknowledged"],
            rows.Select(m => new object?[] { m.Id, m.Kind.ToString(), m.Reason, m.Note, When(m.CreatedAt), m.Kind == ModerationKind.Warning ? "" : m.EndsAt is null ? "Never" : When(m.EndsAt), m.Acknowledged }));
    }

    async Task<object> RenameUser(User me, Form f)
    {
        var u = (await UsersOrFail([f.ReqL("userId", "User ID")]))[0];
        var name = f.S("username"); var display = f.S("displayName");
        if (name is null && display is null) throw new OpError("Enter a new username or display name.");
        var before = $"{u.Username} / {u.DisplayName}";
        if (name is not null)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z0-9]+(_[A-Za-z0-9]+)?$") || name.Length is < 3 or > 20) throw new OpError("Usernames are 3-20 letters/digits with at most one underscore.");
            if (await db.Users.AnyAsync(x => x.Username == name && x.Id != u.Id)) throw new OpError("That username is taken.");
            u.Username = name;
        }
        if (display is not null) { if (display.Length is < 3 or > 20) throw new OpError("Display names are 3-20 characters."); u.DisplayName = display; }
        await db.SaveChangesAsync();
        await Audit(me.Id, "rename-user", "User", u.Id, $"{before} -> {u.Username} / {u.DisplayName}");
        return Result.Ok("Account renamed.", ["userid", "username", "display_name"], [[u.Id, u.Username, u.DisplayName]]);
    }

    async Task<object> VerifiedBadge(User me, Form f)
    {
        var grant = (f.S("mode") ?? "grant") == "grant";
        var uids = f.Ids("userIds"); var gids = f.Ids("groupIds");
        if (uids.Count + gids.Count == 0) throw new OpError("Enter user IDs or group IDs.");
        await UsersOrFail(uids);
        var groups = await db.Groups.Where(g => gids.Contains(g.Id)).Select(g => g.Id).ToListAsync();
        if (groups.Count != gids.Count) throw new OpError("Unknown group id(s): " + string.Join(", ", gids.Except(groups)));
        await db.Users.Where(u => uids.Contains(u.Id)).ExecuteUpdateAsync(s => s.SetProperty(u => u.HasVerifiedBadge, grant));
        await db.Groups.Where(g => gids.Contains(g.Id)).ExecuteUpdateAsync(s => s.SetProperty(g => g.HasVerifiedBadge, grant));
        var reason = f.S("reason") ?? "";
        foreach (var u in uids) await Audit(me.Id, "verified-badge", "User", u, (grant ? "grant" : "revoke") + " " + reason);
        foreach (var g in gids) await Audit(me.Id, "verified-badge", "Group", g, (grant ? "grant" : "revoke") + " " + reason);
        return Result.Ok($"Verified badge {(grant ? "granted to" : "revoked from")} {uids.Count} user(s) and {gids.Count} group(s).", ["type", "id"],
            uids.Select(u => new object?[] { "User", u }).Concat(gids.Select(g => new object?[] { "Group", g })));
    }

    
    async Task<object> GrantRobux(User me, Form f)
    {
        var ids = f.ReqIds("userIds", "User IDs"); var users = await UsersOrFail(ids);
        var amount = f.ReqL("amount", "Amount"); if (amount == 0 || Math.Abs(amount) > 100_000_000) throw new OpError("Amount must be non-zero and at most 100,000,000.");
        var reason = f.Req("reason", "Reason");
        await using var t = await db.Database.BeginTransactionAsync();
        foreach (var u in users)
        {
            var n = await db.Users.Where(x => x.Id == u.Id && x.Robux + amount >= 0).ExecuteUpdateAsync(s => s.SetProperty(x => x.Robux, x => x.Robux + amount));
            if (n == 0) throw new OpError($"{u.Username} would go below 0 Robux.");
            db.Transactions.Add(new Transaction { UserId = u.Id, Kind = TransactionKind.Adjustment, Description = "Roblox admin: " + reason, Amount = amount });
        }
        await db.SaveChangesAsync(); await t.CommitAsync();
        foreach (var u in users) await Audit(me.Id, "grant-robux", "User", u.Id, $"{amount:+#;-#} R$: {reason}");
        var after = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Robux);
        return Result.Ok($"Adjusted {users.Count} balance(s) by {amount:N0} R$.", ["userid", "username", "balance"], users.Select(u => new object?[] { u.Id, u.Username, after[u.Id] }));
    }

    static string NewCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var b = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        return new string(b.Select(x => alphabet[x % alphabet.Length]).ToArray());
    }
    static string Dashed(string c) => string.Join("-", Enumerable.Range(0, c.Length / 4).Select(i => c.Substring(i * 4, 4)));

    async Task<object> CreateRedeemCodes(User me, Form f)
    {
        var type = f.S("type") ?? "robux";
        long robux = 0; CatalogItem? item = null;
        if (type == "robux")
        {
            robux = f.ReqL("robux", "Robux amount");
            if (robux is < 1 or > 100_000_000) throw new OpError("Robux must be between 1 and 100,000,000.");
        }
        else
        {
            var iid = f.ReqL("itemId", "Item ID");
            item = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == iid) ?? throw new OpError("Unknown item id.");
        }
        var quantity = (int)(f.L("quantity") ?? 1); if (quantity is < 1 or > 1_000_000) throw new OpError("Quantity (how many players can redeem) must be at least 1.");
        var days = f.L("expiresInDays"); DateTime? expires = days is > 0 ? DateTime.UtcNow.AddDays(days.Value) : null;
        var note = f.S("note") ?? "";
        var mode = f.S("mode") ?? "named";
        var made = new List<RedeemCode>();
        if (mode == "named")
        {
            var name = RedeemController.Normalize(f.Req("name", "Code name"));
            if (name.Length is < 4 or > 32) throw new OpError("The code name needs 4 to 32 letters or digits (for example ryzonrobux).");
            if (await db.RedeemCodes.AnyAsync(x => x.Code == name)) throw new OpError("A code with that name already exists.");
            made.Add(new RedeemCode { Code = name, Robux = robux, CatalogItemId = item?.Id, MaxUses = quantity, ExpiresAt = expires, Note = note, CreatedBy = me.Id });
        }
        else
        {
            var count = (int)(f.L("count") ?? 1); if (count is < 1 or > 200) throw new OpError("Number of random codes must be 1 to 200.");
            for (var n = 0; n < count; n++)
            {
                var code = NewCode();
                if (await db.RedeemCodes.AnyAsync(x => x.Code == code) || made.Any(m => m.Code == code)) { n--; continue; }
                made.Add(new RedeemCode { Code = code, Robux = robux, CatalogItemId = item?.Id, MaxUses = quantity, ExpiresAt = expires, Note = note, CreatedBy = me.Id });
            }
        }
        db.RedeemCodes.AddRange(made);
        await db.SaveChangesAsync();
        await Audit(me.Id, "create-redeem-codes", "RedeemCode", made[0].Id, $"{made.Count} code(s): {(item is null ? robux + " R$" : "item " + item.Id + " " + item.Name)}, {quantity} redemption(s) each. {note}");
        return Result.Ok($"Created {made.Count} code(s), {quantity} redemption(s) each.", ["code", "reward", "redemptions", "expires"],
            made.Select(m => new object?[] { mode == "named" ? m.Code : Dashed(m.Code), item?.Name ?? $"{m.Robux:N0} R$", m.MaxUses, m.ExpiresAt?.ToString("u") }));
    }

    async Task<object> RedeemCodeList(Form f)
    {
        var q = db.RedeemCodes.AsNoTracking().AsQueryable();
        if (f.S("search") is { } s) { var n = RedeemController.Normalize(s); q = q.Where(c => c.Code.Contains(n) || c.Note.Contains(s)); }
        var rows = await q.OrderByDescending(c => c.Id).Take(200).ToListAsync();
        var items = rows.Where(r => r.CatalogItemId != null).Select(r => r.CatalogItemId!.Value).Distinct().ToList();
        var names = await db.CatalogItems.AsNoTracking().Where(i => items.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Name);
        return Result.Ok($"{rows.Count} code(s).", ["code", "robux", "item", "used", "expires", "note"],
            rows.Select(r => new object?[] { r.Code, r.Robux, r.CatalogItemId is { } id ? names.GetValueOrDefault(id, "#" + id) : null, $"{r.Uses}/{r.MaxUses}", r.ExpiresAt?.ToString("u"), r.Note }));
    }

    async Task<object> DeleteRedeemCode(User me, Form f)
    {
        var code = RedeemController.Normalize(f.Req("code", "Code"));
        var rc = await db.RedeemCodes.FirstOrDefaultAsync(c => c.Code == code) ?? throw new OpError("Unknown code.");
        db.RedeemCodes.Remove(rc); await db.RedeemCodeUses.Where(u => u.CodeId == rc.Id).ExecuteDeleteAsync(); await db.SaveChangesAsync();
        await Audit(me.Id, "delete-redeem-code", "RedeemCode", rc.Id, code);
        return Result.Ok("Code deleted.");
    }

    async Task<object> PlusMembership(User me, Form f)
    {
        var users = await UsersOrFail(f.ReqIds("userIds", "User IDs")); var grant = (f.S("mode") ?? "grant") == "grant";
        var svc = HttpContext.RequestServices.GetRequiredService<Rbx.Api.Premium.PremiumService>();
        foreach (var u in users)
        {
            if (grant) await svc.GrantAsync(u.Id, SubscriptionsController.PlusTier, DateTime.UtcNow);
            else await db.PremiumMemberships.Where(p => p.UserId == u.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.ExpiresAt, DateTime.UtcNow).SetProperty(p => p.RenewalEnabled, false));
            await Audit(me.Id, "plus-membership", "User", u.Id, grant ? "granted" : "ended");
        }
        var rows = await db.PremiumMemberships.AsNoTracking().Where(p => users.Select(u => u.Id).Contains(p.UserId)).ToListAsync();
        return Result.Ok($"Roblox Plus {(grant ? "started for" : "ended for")} {users.Count} account(s).", ["userid", "active", "expires", "renews"],
            users.Select(u => { var m = rows.FirstOrDefault(r => r.UserId == u.Id); return new object?[] { u.Id, m is not null && m.ExpiresAt > DateTime.UtcNow, When(m?.ExpiresAt), m?.RenewalEnabled ?? false }; }));
    }

    async Task<object> Transactions(Form f)
    {
        var uid = f.L("userId"); var gid = f.L("groupId");
        if (uid is null && gid is null) throw new OpError("Enter a user ID or a group ID.");
        var q = db.Transactions.AsNoTracking().AsQueryable();
        if (uid is { } u) q = q.Where(t => t.UserId == u);
        if (gid is { } g) q = q.Where(t => t.CounterpartyGroupId == g);
        if (f.L("otherPartyId") is { } o) q = q.Where(t => t.CounterpartyUserId == o || t.CounterpartyGroupId == o);
        if (f.S("kind") is { } k && k != "any") q = Enum.TryParse<TransactionKind>(k, out var kind) ? q.Where(t => t.Kind == kind) : throw new OpError("Unknown transaction type.");
        if (f.D("start") is { } s) q = q.Where(t => t.CreatedAt >= s);
        if (f.D("end") is { } e) q = q.Where(t => t.CreatedAt < e.AddDays(1));
        if (f.L("min") is { } mn) q = q.Where(t => Math.Abs(t.Amount) >= mn);
        if (f.L("max") is { } mx) q = q.Where(t => Math.Abs(t.Amount) <= mx);
        if (f.S("assetName") is { } an) q = q.Where(t => EF.Functions.ILike(t.Description, "%" + an.Replace("%", "") + "%"));
        var rows = await q.OrderByDescending(t => t.Id).Take(500).ToListAsync();
        return Result.Ok($"{rows.Count} transaction(s).", ["id", "date", "member", "type", "description", "amount", "other_party"],
            rows.Select(t => new object?[] { t.Id, When(t.CreatedAt), t.UserId, t.Kind.ToString(), t.Description, t.Amount, t.CounterpartyUserId is { } cu ? $"User {cu}" : t.CounterpartyGroupId is { } cg ? $"Group {cg}" : "" }));
    }

    
    
    async Task<JsonElement> RobloxJson(string url)
    {
        var c = http.CreateClient("roblox-public"); c.Timeout = TimeSpan.FromSeconds(20);
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        var cookiePath = Environment.GetEnvironmentVariable("RBX_ALT_COOKIE_FILE") ?? @"C:\Users\Administrator\ryzon\render\.secrets\alt.cookie";
        if (System.IO.File.Exists(cookiePath))
        {
            var token = System.IO.File.ReadAllText(cookiePath).Trim();
            if (!token.StartsWith(".ROBLOSECURITY=")) token = ".ROBLOSECURITY=" + token;
            c.DefaultRequestHeaders.Add("Cookie", token);
        }
        
        for (var attempt = 0; ; attempt++)
        {
            using var res = await c.GetAsync(url);
            if (res.IsSuccessStatusCode) return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone();
            if (attempt < 4 && (res.StatusCode == HttpStatusCode.TooManyRequests || (int)res.StatusCode >= 500))
            {
                var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromMilliseconds(750 * Math.Pow(2, attempt));
                await Task.Delay(wait > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : wait);
                continue;
            }
            throw new OpError($"Roblox answered {(int)res.StatusCode} for {new Uri(url).AbsolutePath}.");
        }
    }

    
    static readonly HashSet<int> CopyableTypes = [2, 8, 11, 12, 17, 18, 19, 24, 27, 28, 29, 30, 31, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 61, 64, 65, 66, 67, 68, 69, 70, 71, 72, 76, 77, 78, 79, ProfileBackgrounds.AssetType];

    async Task<CatalogItem> CopyOne(long robloxId, string? name, string? description, long? price, string limited, int? quantity, long creatorUserId)
    {
        var d = await RobloxJson($"https://economy.roblox.com/v2/assets/{robloxId}/details");
        var type = d.GetProperty("AssetTypeId").GetInt32();
        if (!CopyableTypes.Contains(type)) throw new OpError($"Asset {robloxId} is asset type {type}, which isn't an avatar item.");
        var item = new CatalogItem
        {
            ItemType = ItemType.Asset, AssetTypeId = type, Name = name ?? d.GetProperty("Name").GetString() ?? $"Asset {robloxId}",
            Description = description ?? (d.TryGetProperty("Description", out var de) ? de.GetString() ?? "" : ""),
            CreatorType = CreatorType.User, CreatorTargetId = creatorUserId, IsForSale = price is not null, PriceRobux = price, SourceAssetId = robloxId, Source = RowSource.Operator,
            CreatedAt = d.TryGetProperty("Created", out var created) && created.ValueKind == JsonValueKind.String && created.TryGetDateTimeOffset(out var timestamp)
                ? timestamp.UtcDateTime : DateTime.UtcNow,
            Limited = limited switch { "limited" => LimitedKind.Limited, "limitedu" => LimitedKind.LimitedUnique, _ => LimitedKind.None },
        };
        if (item.Limited == LimitedKind.LimitedUnique) { if (quantity is null or < 1) throw new OpError("A Limited U item needs a stock quantity."); item.TotalQuantity = item.RemainingQuantity = quantity; }
        db.CatalogItems.Add(item); await db.SaveChangesAsync();
        
        if (type == ProfileBackgrounds.AssetType)
            try { await StoreBackground(item); }
            catch { db.CatalogItems.Remove(item); await db.SaveChangesAsync(); throw; }
        await CreatorOwnership.GrantCreatorCopiesAsync(db, [item]);
        return item;
    }

    async Task StoreBackground(CatalogItem item)
    {
        var c = http.CreateClient("roblox-public"); c.Timeout = TimeSpan.FromSeconds(30); c.MaxResponseContentBufferSize = 12 * 1024 * 1024;
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        try { await ProfileBackgrounds.StoreAsync(c, store, item, avatarRender.BackgroundImage); }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException) { throw new OpError(e.Message); }
    }

    
    
    async Task<object> BackgroundCopy(User me, Form f)
    {
        var ids = f.Ids("robloxAssetIds");
        if (f.L("robloxUserId") is { } robloxUser)
        {
            var worn = (await RobloxJson($"https://avatar.roblox.com/v1/users/{robloxUser}/avatar")).GetProperty("assets").EnumerateArray()
                .Where(a => a.GetProperty("assetType").GetProperty("id").GetInt32() == ProfileBackgrounds.AssetType).Select(a => a.GetProperty("id").GetInt64()).ToList();
            if (worn.Count == 0 && ids.Count == 0) return Result.Fail($"Roblox does not list a profile background for user {robloxUser}. Enter the background's asset ID instead.");
            ids = [.. ids, .. worn.Except(ids)];
        }
        if (ids.Count == 0) return Result.Fail("Enter a background asset ID or a Roblox user ID.");
        var creator = f.L("creatorUserId") ?? 1; await UsersOrFail([creator]);
        var equip = f.L("equipUserId"); if (equip is { } target) await UsersOrFail([target]);
        var price = f.L("price"); if (price is < 0) throw new OpError("Price can't be negative.");
        var done = new List<CatalogItem>(); var errors = new List<string>();
        foreach (var id in ids.Take(50))
        {
            try
            {
                var item = await db.CatalogItems.FirstOrDefaultAsync(i => i.SourceAssetId == id && i.ItemType == ItemType.Asset);
                if (item is null) item = await CopyOne(id, null, null, price, "none", null, creator);
                else if (item.AssetTypeId != ProfileBackgrounds.AssetType) throw new OpError("That asset is not a profile background.");
                else await StoreBackground(item);
                if (item.AssetTypeId != ProfileBackgrounds.AssetType) throw new OpError("That asset is not a profile background.");
                done.Add(item);
            }
            catch (OpError e) { errors.Add($"{id}: {e.Message}"); }
            catch (Exception e) { log.LogWarning(e, "background copy {Id}", id); errors.Add($"{id}: {e.Message}"); }
        }
        if (done.Count == 0) return Result.Fail("Nothing was copied. " + string.Join("; ", errors));
        if (equip is { } user)
        {
            var first = done[0];
            if (!await db.UserAssets.AnyAsync(a => a.UserId == user && a.CatalogItemId == first.Id))
                db.UserAssets.Add(new UserAsset { UserId = user, CatalogItemId = first.Id, Acquisition = AcquisitionKind.Grant });
            var old = await db.UserWornItems.Where(w => w.UserId == user && db.CatalogItems.Any(i => i.Id == w.CatalogItemId && i.AssetTypeId == ProfileBackgrounds.AssetType)).ToListAsync();
            db.UserWornItems.RemoveRange(old.Where(w => w.CatalogItemId != first.Id));
            if (old.All(w => w.CatalogItemId != first.Id)) db.UserWornItems.Add(new UserWornItem { UserId = user, CatalogItemId = first.Id });
            await db.SaveChangesAsync();
        }
        foreach (var i in done) await Audit(me.Id, "background-copy", "CatalogItem", i.Id, $"from Roblox asset {i.SourceAssetId}" + (equip is { } u && i == done[0] ? $", worn by user {u}" : ""));
        return Result.Ok($"Copied {done.Count} background(s){(equip is { } shown ? $"; user {shown} now shows {done[0].Name}" : "")}.{(errors.Count > 0 ? " Skipped: " + string.Join("; ", errors) : "")}",
            ["item_id", "name", "source_asset", "link"], done.Select(i => new object?[] { i.Id, i.Name, i.SourceAssetId, $"/catalog/{i.Id}" }));
    }

    async Task<object> AssetCopy(User me, Form f)
    {
        var ids = f.ReqIds("robloxAssetIds", "Roblox asset IDs");
        var creator = f.L("creatorUserId") ?? 1; await UsersOrFail([creator]);
        var price = f.L("price"); if (price is < 0) throw new OpError("Price can't be negative.");
        var made = new List<CatalogItem>(); var errors = new List<string>();
        foreach (var id in ids)
        {
            if (await db.CatalogItems.AnyAsync(i => i.SourceAssetId == id && i.ItemType == ItemType.Asset) && f.S("allowDuplicate") != "true") { errors.Add($"{id}: already copied"); continue; }
            try { made.Add(await CopyOne(id, ids.Count == 1 ? f.S("name") : null, ids.Count == 1 ? f.S("description") : null, price, f.S("limited") ?? "none", (int?)f.L("quantity"), creator)); }
            catch (OpError e) { errors.Add($"{id}: {e.Message}"); }
            catch (Exception e) { log.LogWarning(e, "asset copy {Id}", id); errors.Add($"{id}: {e.Message}"); }
        }
        foreach (var i in made) await Audit(me.Id, "asset-copy", "CatalogItem", i.Id, $"from Roblox asset {i.SourceAssetId}");
        if (made.Count == 0) return Result.Fail("Nothing was copied. " + string.Join("; ", errors));
        return Result.Ok($"Copied {made.Count} asset(s).{(errors.Count > 0 ? " Skipped: " + string.Join("; ", errors) : "")}", ["item_id", "name", "asset_type", "price", "source_asset", "link"],
            made.Select(i => new object?[] { i.Id, i.Name, Taxonomy.AssetTypes.GetValueOrDefault(i.AssetTypeId, i.AssetTypeId.ToString()), i.PriceRobux?.ToString() ?? "Off sale", i.SourceAssetId, $"/catalog/{i.Id}" }));
    }

    async Task<object> BundleCopy(User me, Form f)
    {
        var rid = f.ReqL("robloxBundleId", "Roblox bundle ID");
        var d = await RobloxJson($"https://catalog.roblox.com/v1/bundles/{rid}/details");
        var type = d.GetProperty("bundleType").GetString() switch { "BodyParts" => 1, "AvatarAnimations" => 2, "Shoes" => 3, "DynamicHead" => 4, "DynamicHeadAvatar" => 5, _ => 1 };
        var price = f.L("price"); if (price is < 0) throw new OpError("Price can't be negative.");
        JsonElement? defaultOutfit = null;
        var outfitRef = d.GetProperty("items").EnumerateArray().FirstOrDefault(i => i.GetProperty("type").GetString() == "UserOutfit");
        if (outfitRef.ValueKind == JsonValueKind.Object) {
            var outfitId = outfitRef.GetProperty("id").GetInt64();
            try { defaultOutfit = await RobloxJson($"https://avatar.roblox.com/v1/outfits/{outfitId}/details"); }
            catch (Exception e) { log.LogWarning(e, "bundle default outfit {Id}", outfitId); throw new OpError("Could not load the bundle's default outfit; the bundle was not created."); }
        }
        var parts = new List<long>(); var copied = 0; var skipped = new List<string>();
        var sourceItems = d.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("type").GetString() == "Asset").ToList();
        // The source bundle's default outfit may supply classic clothing separately.
        // Preserve those templates instead of showing an undressed body package.
        if (defaultOutfit is { } defaultModel && defaultModel.TryGetProperty("assets", out var defaultAssets))
            foreach (var asset in defaultAssets.EnumerateArray())
                if (asset.TryGetProperty("assetType", out var assetType) && assetType.GetProperty("id").GetInt32() is 2 or 11 or 12
                    && sourceItems.All(i => i.GetProperty("id").GetInt64() != asset.GetProperty("id").GetInt64())) sourceItems.Add(asset);
        foreach (var it in sourceItems)
        {
            var aid = it.GetProperty("id").GetInt64();
            var existing = await db.CatalogItems.Where(i => i.SourceAssetId == aid && i.ItemType == ItemType.Asset).Select(i => (long?)i.Id).FirstOrDefaultAsync();
            if (existing is { } e) { parts.Add(e); continue; }
            try { parts.Add((await CopyOne(aid, null, null, null, "none", null, 1)).Id); copied++; await Task.Delay(120); }
            catch (OpError err) { var partName = it.TryGetProperty("name", out var n) ? n.GetString() : aid.ToString(); skipped.Add($"{partName}: {err.Message}"); }
            catch (Exception err) { log.LogWarning(err, "bundle copy item {Id}", aid); skipped.Add($"asset {aid}: {err.Message}"); }
        }
        if (skipped.Count > 0) throw new OpError("Bundle was not created because some components failed to import: " + string.Join("; ", skipped));
        if (parts.Count == 0) throw new OpError("None of the bundle's items could be copied." + (skipped.Count > 0 ? " " + string.Join("; ", skipped) : ""));
        var b = await OperatorCommands.CreateBundleAsync(db, f.S("name") ?? d.GetProperty("name").GetString() ?? $"Bundle {rid}", d.TryGetProperty("description", out var de) ? de.GetString() ?? "" : "", type, price, parts, me.Id);
        if (defaultOutfit is { } definition) {
            var outfit = await db.UserOutfits.SingleAsync(o => o.SourceBundleId == b.Id);
            BundleOutfits.ApplyDefaultOutfit(outfit, definition);
            await db.SaveChangesAsync();
        }
        await Audit(me.Id, "bundle-copy", "CatalogItem", b.Id, $"from Roblox bundle {rid} ({parts.Count} items, {copied} newly copied)" + (skipped.Count > 0 ? $"; skipped: {string.Join("; ", skipped)}" : ""));
        return Result.Ok($"Created bundle {b.Name} with {parts.Count} item(s) ({copied} newly copied)." + (skipped.Count > 0 ? " Skipped: " + string.Join("; ", skipped) : ""), ["bundle_id", "name", "type", "price", "items", "link"],
            [[b.Id, b.Name, BundlesController.TypeNames[type], price?.ToString() ?? "Off sale", parts.Count, $"/bundles/{b.Id}"]]);
    }

    async Task<object> UserAssets(Form f)
    {
        var uid = f.ReqL("userId", "User ID"); await UsersOrFail([uid]);
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.UserId == uid).Include(a => a.Item).OrderByDescending(a => a.Id).Take(1000).ToListAsync();
        return Result.Ok($"{rows.Count} item(s).", ["user_asset_id", "item_id", "name", "type", "serial", "acquired_by", "resale_price"],
            rows.Select(a => new object?[] { a.Id, a.CatalogItemId, a.Item.Name, a.Item.ItemType == ItemType.Bundle ? "Bundle" : Taxonomy.AssetTypes.GetValueOrDefault(a.Item.AssetTypeId, ""), a.SerialNumber, a.Acquisition.ToString(), a.ResalePrice }));
    }

    async Task<object> GrantItem(User me, Form f)
    {
        var ids = f.ReqIds("userIds", "User IDs"); var users = await UsersOrFail(ids);
        var it = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == f.ReqL("itemId", "Item ID")) ?? throw new OpError("Unknown item id.");
        var limited = it.Limited != LimitedKind.None || it.TotalQuantity is not null; var granted = new List<User>();
        foreach (var u in users)
        {
            if (!limited && await db.UserAssets.AnyAsync(a => a.UserId == u.Id && a.CatalogItemId == it.Id)) continue;
            int? serial = null;
            if (limited && (it.Limited == LimitedKind.LimitedUnique || it.TotalQuantity is not null))
            {
                serial = (await db.UserAssets.Where(a => a.CatalogItemId == it.Id).MaxAsync(a => a.SerialNumber) ?? 0) + 1;
                if (it.TotalQuantity is { } total && serial > total) throw new OpError($"No copies left (stock {total}).");
            }
            db.UserAssets.Add(new UserAsset { UserId = u.Id, CatalogItemId = it.Id, Acquisition = AcquisitionKind.Grant, SerialNumber = serial, Collectible = limited });
            await db.SaveChangesAsync(); granted.Add(u);
        }
        foreach (var u in granted) await Audit(me.Id, "grant-item", "User", u.Id, $"item {it.Id} {it.Name}");
        return Result.Ok($"Granted {it.Name} to {granted.Count} user(s){(granted.Count < users.Count ? $" ({users.Count - granted.Count} already owned it)" : "")}.", ["userid", "username"], granted.Select(u => new object?[] { u.Id, u.Username }));
    }

    async Task<object> RevokeItem(User me, Form f)
    {
        var ids = f.ReqIds("userAssetIds", "User asset IDs");
        var rows = await db.UserAssets.Where(a => ids.Contains(a.Id)).Include(a => a.Item).ToListAsync();
        if (rows.Count == 0) throw new OpError("No matching copies.");
        var inTrade = await db.TradeItems.Where(t => ids.Contains(t.UserAssetId)).Select(t => t.UserAssetId).Distinct().ToListAsync();
        await db.UserWornItems.Where(w => rows.Select(r => r.UserId).Contains(w.UserId) && rows.Select(r => r.CatalogItemId).Contains(w.CatalogItemId)).ExecuteDeleteAsync();
        if (inTrade.Count > 0) await db.TradeItems.Where(t => inTrade.Contains(t.UserAssetId)).ExecuteDeleteAsync();
        db.UserAssets.RemoveRange(rows); await db.SaveChangesAsync();
        foreach (var r in rows) await Audit(me.Id, "revoke-item", "User", r.UserId, $"user asset {r.Id} ({r.Item.Name})");
        return Result.Ok($"Revoked {rows.Count} copy(ies).", ["user_asset_id", "owner", "item"], rows.Select(r => new object?[] { r.Id, r.UserId, r.Item.Name }));
    }

    async Task<object> AssetTransfer(User me, Form f)
    {
        var copy = await db.UserAssets.Include(a => a.Item).FirstOrDefaultAsync(a => a.Id == f.ReqL("userAssetId", "User asset ID")) ?? throw new OpError("Unknown user asset id.");
        var to = (await UsersOrFail([f.ReqL("toUserId", "Recipient user ID")]))[0];
        if (copy.UserId == to.Id) throw new OpError("That user already holds this copy.");
        if (!copy.Collectible && await db.UserAssets.AnyAsync(a => a.UserId == to.Id && a.CatalogItemId == copy.CatalogItemId)) throw new OpError("The recipient already owns this item.");
        var from = copy.UserId;
        await db.UserWornItems.Where(w => w.UserId == from && w.CatalogItemId == copy.CatalogItemId).ExecuteDeleteAsync();
        copy.UserId = to.Id; copy.ResalePrice = null; await db.SaveChangesAsync();
        await Audit(me.Id, "asset-transfer", "UserAsset", copy.Id, $"{copy.Item.Name}: user {from} -> user {to.Id}");
        return Result.Ok($"Transferred {copy.Item.Name} to {to.Username}.", ["user_asset_id", "item", "from", "to"], [[copy.Id, copy.Item.Name, from, to.Id]]);
    }

    async Task<object> CollectibleAudit(Form f)
    {
        var id = f.ReqL("itemId", "Item ID");
        var it = await db.CatalogItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id) ?? throw new OpError("Unknown item id.");
        var rows = await db.UserAssets.AsNoTracking().Where(a => a.CatalogItemId == id).OrderBy(a => a.SerialNumber).ThenBy(a => a.Id)
            .Join(db.Users, a => a.UserId, u => u.Id, (a, u) => new { a.Id, a.SerialNumber, u.Username, a.UserId, a.Acquisition, a.ResalePrice, a.Collectible }).Take(5000).ToListAsync();
        return Result.Ok($"{it.Name}: {rows.Count} cop(ies), RAP {it.RecentAveragePrice:N0}, stock {(it.TotalQuantity is { } q ? $"{it.RemainingQuantity}/{q}" : "unlimited")}.",
            ["user_asset_id", "serial", "owner_id", "owner", "acquired_by", "collectible", "for_resale_at"], rows.Select(r => new object?[] { r.Id, r.SerialNumber, r.UserId, r.Username, r.Acquisition.ToString(), r.Collectible, r.ResalePrice }));
    }

    async Task<object> ItemLookup(Form f)
    {
        var q = f.Req("query", "Item ID or name");
        var items = long.TryParse(q, out var id) ? db.CatalogItems.AsNoTracking().Where(i => i.Id == id || i.SourceAssetId == id) : db.CatalogItems.AsNoTracking().Where(i => EF.Functions.ILike(i.Name, "%" + q.Replace("%", "") + "%"));
        var rows = await items.OrderBy(i => i.Id).Take(200).ToListAsync();
        return Result.Ok($"{rows.Count} item(s).", ["item_id", "kind", "name", "type", "price", "status", "source_asset", "creator"],
            rows.Select(i => new object?[] { i.Id, i.ItemType.ToString(), i.Name, i.ItemType == ItemType.Bundle ? BundlesController.TypeNames.GetValueOrDefault(i.BundleType ?? 1, "") : Taxonomy.AssetTypes.GetValueOrDefault(i.AssetTypeId, ""),
                i.IsForSale ? i.PriceRobux : null, i.TakenDownAt is null ? i.IsForSale ? "On sale" : "Off sale" : "Taken down: " + i.TakedownReason, i.SourceAssetId, $"{i.CreatorType} {i.CreatorTargetId}" }));
    }

    async Task<object> Takedown(User me, Form f, bool down)
    {
        var ids = f.ReqIds("itemIds", "Item IDs"); var reason = down ? f.Req("reason", "Reason") : f.S("reason") ?? "";
        var items = await db.CatalogItems.Where(i => ids.Contains(i.Id)).ToListAsync();
        if (items.Count != ids.Count) throw new OpError("Unknown item id(s): " + string.Join(", ", ids.Except(items.Select(i => i.Id))));
        foreach (var i in items) { i.TakenDownAt = down ? DateTime.UtcNow : null; i.TakedownReason = down ? reason : ""; i.UpdatedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync();
        if (down) await db.UserWornItems.Where(w => ids.Contains(w.CatalogItemId)).ExecuteDeleteAsync(); 
        foreach (var i in items) await Audit(me.Id, down ? "asset-takedown" : "asset-restore", "CatalogItem", i.Id, reason);
        return Result.Ok($"{(down ? "Took down" : "Restored")} {items.Count} item(s).", ["item_id", "name"], items.Select(i => new object?[] { i.Id, i.Name }));
    }

    async Task<object> ItemSale(User me, Form f)
    {
        var it = await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == f.ReqL("itemId", "Item ID")) ?? throw new OpError("Unknown item id.");
        var price = f.L("price"); if (price is < 0) throw new OpError("Price can't be negative.");
        it.IsForSale = price is not null; it.PriceRobux = price; it.UpdatedAt = DateTime.UtcNow;
        if (f.S("name") is { } n) it.Name = n; if (f.S("description") is { } d) it.Description = d;
        await db.SaveChangesAsync();
        await Audit(me.Id, "item-sale", "CatalogItem", it.Id, price is null ? "off sale" : $"on sale for {price}");
        return Result.Ok($"{it.Name} is {(price is null ? "off sale" : $"on sale for {price:N0} R$")}.", ["item_id", "name", "price"], [[it.Id, it.Name, price]]);
    }

    
    async Task<object> UniverseStatus(User me, Form f)
    {
        var id = f.L("universeId"); var q = f.S("query");
        if (id is { } uid && f.S("set") is { } set && set != "none")
        {
            var e = await db.Experiences.FirstOrDefaultAsync(x => x.Id == uid) ?? throw new OpError("Unknown universe id.");
            e.IsPublic = set == "public"; e.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync();
            await Audit(me.Id, "universe-status", "Universe", uid, set);
        }
        var games = db.Experiences.AsNoTracking();
        if (id is { } i2) games = games.Where(e => e.Id == i2); else if (q is not null) games = games.Where(e => EF.Functions.ILike(e.Name, "%" + q.Replace("%", "") + "%"));
        var rows = await games.OrderBy(e => e.Id).Take(200).ToListAsync();
        return Result.Ok($"{rows.Count} experience(s).", ["universe_id", "root_place", "name", "creator", "status", "visits", "genre"],
            rows.Select(e => new object?[] { e.Id, e.RootPlaceId, e.Name, $"{e.CreatorType} {e.CreatorTargetId}", e.IsPublic ? "Public" : "Private", e.Visits, e.Genre }));
    }

    async Task<object> CreateBadge(User me, Form f)
    {
        var uid = f.ReqL("universeId", "Universe ID");
        if (!await db.Experiences.AnyAsync(e => e.Id == uid)) throw new OpError("Unknown universe id.");
        var b = new Badge { UniverseId = uid, Name = f.Req("name", "Name"), Description = f.S("description") ?? "", IconImageAssetId = f.L("iconImageAssetId") };
        db.Badges.Add(b); await db.SaveChangesAsync();
        await Audit(me.Id, "create-badge", "Badge", b.Id, b.Name);
        return Result.Ok($"Created badge {b.Name}.", ["badge_id", "name", "universe", "link"], [[b.Id, b.Name, uid, $"/badges/{b.Id}"]]);
    }

    async Task<object> AwardBadge(User me, Form f)
    {
        var bid = f.ReqL("badgeId", "Badge ID"); var users = await UsersOrFail(f.ReqIds("userIds", "User IDs"));
        var done = new List<User>();
        foreach (var u in users) if (await BadgesController.AwardAsync(db, u.Id, bid)) done.Add(u);
        foreach (var u in done) await Audit(me.Id, "award-badge", "User", u.Id, $"badge {bid}");
        return Result.Ok($"Awarded to {done.Count} of {users.Count} user(s).", ["userid", "username"], done.Select(u => new object?[] { u.Id, u.Username }));
    }

    async Task<object> BadgeScrub(User me, Form f)
    {
        var b = await db.Badges.FirstOrDefaultAsync(x => x.Id == f.ReqL("badgeId", "Badge ID")) ?? throw new OpError("Unknown badge id.");
        var before = $"{b.Name} | {b.Description} | {(b.IsEnabled ? "enabled" : "disabled")}";
        if (f.S("scrub") == "true") { b.Name = "[ Content Deleted ]"; b.Description = "[ Content Deleted ]"; b.IconImageAssetId = null; }
        if (f.S("name") is { } n) b.Name = n; if (f.S("description") is { } d) b.Description = d;
        if (f.S("enabled") is "enable" or "disable") b.IsEnabled = f.S("enabled") == "enable";
        b.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync();
        await Audit(me.Id, "badge-scrub", "Badge", b.Id, before);
        return Result.Ok("Badge updated.", ["badge_id", "name", "description", "enabled"], [[b.Id, b.Name, b.Description, b.IsEnabled]]);
    }

    
    async Task<object> SendMessage(User me, Form f)
    {
        var all = f.S("audience") == "all";
        var ids = all ? await db.Users.Select(u => u.Id).ToListAsync() : (await UsersOrFail(f.ReqIds("userIds", "User IDs"))).Select(u => u.Id).ToList();
        var subject = f.Req("subject", "Subject"); var body = f.Req("body", "Message");
        foreach (var u in ids) MessagesController.Send(db, u, subject, body);
        await db.SaveChangesAsync();
        await Audit(me.Id, "send-message", all ? "All" : "User", all ? 0 : ids[0], $"{subject} -> {ids.Count} user(s)");
        return Result.Ok($"Sent \"{subject}\" to {ids.Count} user(s).");
    }

    async Task<object> UserMessages(Form f)
    {
        var uid = f.ReqL("userId", "User ID");
        var rows = await db.SystemMessages.AsNoTracking().Where(m => m.UserId == uid).OrderByDescending(m => m.Id).Take(500).ToListAsync();
        return Result.Ok($"{rows.Count} message(s).", ["id", "sent", "subject", "body", "read", "archived"], rows.Select(m => new object?[] { m.Id, When(m.CreatedAt), m.Subject, m.Body, m.IsRead, m.IsArchived }));
    }

    
    async Task<object> GroupLookup(Form f)
    {
        var q = f.Req("query", "Group ID or name");
        var groups = long.TryParse(q, out var id) ? db.Groups.AsNoTracking().Where(g => g.Id == id) : db.Groups.AsNoTracking().Where(g => EF.Functions.ILike(g.Name, "%" + q.Replace("%", "") + "%"));
        var rows = await groups.OrderBy(g => g.Id).Take(100).Select(g => new { g.Id, g.Name, g.OwnerId, g.Funds, g.HasVerifiedBadge, g.CreatedAt, Members = db.GroupMembers.Count(m => m.GroupId == g.Id) }).ToListAsync();
        return Result.Ok($"{rows.Count} group(s).", ["group_id", "name", "owner_id", "members", "funds", "verified", "created"],
            rows.Select(g => new object?[] { g.Id, g.Name, g.OwnerId, g.Members, g.Funds, g.HasVerifiedBadge, When(g.CreatedAt) }));
    }

    
    async Task<object> UgcWhitelist(User me, Form f)
    {
        var grant = (f.S("mode") ?? "grant") == "grant";
        var users = await UsersOrFail(f.Ids("userIds"));
        if (users.Count == 0) throw new OpError("Enter user IDs.");
        foreach (var u in users)
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(u.Settings) ? "{}" : u.Settings)!.AsObject();
            node["ugcWhitelisted"] = grant;
            u.Settings = node.ToJsonString();
            await Audit(me.Id, "ugc-whitelist", "User", u.Id, grant ? "granted" : "revoked");
        }
        await db.SaveChangesAsync();
        return Result.Ok($"UGC upload access {(grant ? "granted to" : "removed from")} {users.Count} user(s).", ["userid", "username", "ugc"], users.Select(u => new object?[] { u.Id, u.Username, grant }));
    }

    async Task<object> ToolboxAccess(User me, Form f)
    {
        var u = (await UsersOrFail([f.ReqL("userId", "User ID")]))[0]; var grant = (f.S("mode") ?? "grant") == "grant";
        if (!grant && u.Id == me.Id) throw new OpError("You cannot remove your own access.");
        u.IsAdmin = grant;
        if (grant)
        {
            var roles = new[] { f.S("department"), f.S("department2") }.Where(r => r is not null).Select(r => r!).Distinct().ToList();
            if (roles.Count == 0) throw new OpError("Choose a department.");   // never grant everything by default
            if (roles.Any(r => !AllRoles.Contains(r))) throw new OpError("Unknown department.");
            if (u.Id == me.Id && !roles.Contains("admins")) throw new OpError("You cannot take the admin role from yourself.");
            var node = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(u.Settings) ? "{}" : u.Settings)!.AsObject();
            node["toolboxRoles"] = new System.Text.Json.Nodes.JsonArray(roles.Select(r => (System.Text.Json.Nodes.JsonNode)r).ToArray());
            u.Settings = node.ToJsonString();
        }
        await db.SaveChangesAsync();
        if (!grant) await db.Sessions.Where(s => s.UserId == u.Id).ExecuteDeleteAsync();
        await Audit(me.Id, "toolbox-access", "User", u.Id, grant ? "granted" : "revoked");
        return Result.Ok($"Toolbox access {(grant ? "granted to" : "removed from")} {u.Username}.", ["userid", "username", "toolbox", "roles"], [[u.Id, u.Username, grant, string.Join(", ", RolesOf(u))]]);
    }

    async Task<object> AuditLog(Form f)
    {
        var q = db.AdminAudit.AsNoTracking().AsQueryable();
        if (f.L("adminUserId") is { } a) q = q.Where(x => x.AdminUserId == a);
        if (f.S("targetType") is { } t && t != "any") q = q.Where(x => x.TargetType == t);
        if (f.L("targetId") is { } id) q = q.Where(x => x.TargetId == id);
        if (f.S("action") is { } act) q = q.Where(x => x.Action == act);
        var rows = await q.OrderByDescending(x => x.Id).Take(500).Join(db.Users, x => x.AdminUserId, u => u.Id, (x, u) => new { x, u.Username }).ToListAsync();
        return Result.Ok($"{rows.Count} entr(ies).", ["id", "time", "agent", "operation", "target", "details"],
            rows.Select(r => new object?[] { r.x.Id, When(r.x.CreatedAt), r.Username, r.x.Action, $"{r.x.TargetType} {r.x.TargetId}", r.x.Details }));
    }


}
