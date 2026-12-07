using System.Text.Json;
using System.Xml;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;





[ApiController]
[Route("/creator-hub/api/experiences/{id:long}")]
public class CreatorExperienceController(AppDb db, CreatorStore store, GameJobs jobs, IHttpClientFactory http, IConfiguration config) : ControllerBase
{
    
    const long MaxPlaceBytes = 200 * 1024 * 1024;
    const int MaxEntries = 100;

    async Task<(CurrentUser Me, Experience Game)> Own(long id)
    {
        var me = HttpContext.RequireUser();
        var game = await db.Experiences.FirstOrDefaultAsync(e => e.Id == id && e.CreatorType == CreatorType.User && e.CreatorTargetId == me.Id)
            ?? throw ApiException.NotFound("Experience not found.");
        return (me, game);
    }

    async Task<Dictionary<long, string>> Names(IEnumerable<long> ids)
    {
        var list = ids.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Username);
    }

    static string Text(JsonElement body, string key, int max, bool required = false)
    {
        var value = body.ValueKind == JsonValueKind.Object && body.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
        if (required && value.Length == 0) throw ApiException.BadRequest(1, $"{key} is required.");
        return value.Length <= max ? value : throw ApiException.BadRequest(2, $"{key} is limited to {max} characters.");
    }

    

    
    [HttpGet("places")]
    public async Task<object> Places(long id, [FromQuery] long? placeId = null)
    {
        var (_, game) = await Own(id);
        var data = store.Read(id);
        var part = placeId is { } wanted && wanted != game.RootPlaceId
            ? data.Places.FirstOrDefault(p => p.PlaceId == wanted) ?? throw ApiException.NotFound("No such place.") : null;
        var versions = part?.Versions ?? data.Versions;
        var names = await Names(versions.Select(v => v.UserId));
        return new
        {
            placeId = part?.PlaceId ?? game.RootPlaceId, rootPlaceId = game.RootPlaceId, published = part?.Published ?? data.Published,
            privateServers = data.PrivateServers,
            places = new[] { new { placeId = game.RootPlaceId, name = game.Name, root = true } }
                .Concat(data.Places.Select(p => new { placeId = p.PlaceId, name = p.Name, root = false })),
            versions = versions.OrderByDescending(v => v.Number).Select(v => new { number = v.Number, bytes = v.Bytes, created = v.Created, creator = names.GetValueOrDefault(v.UserId) }),
        };
    }

    
    [HttpPost("subplaces")]
    public async Task<object> AddPlace(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var name = Text(body, "name", 50, required: true);
        if (store.Read(id).Places.Count >= 20) throw ApiException.Conflict(12, "The limit is 20 places.");
        var placeId = await db.Database.SqlQueryRaw<long>("SELECT nextval('place_ids') AS \"Value\"").SingleAsync();
        store.ChangeShared(d => d.SubPlaces[placeId] = id);
        store.Change(id, me.Id, $"Added place {name}", d => d.Places.Add(new SubPlace { PlaceId = placeId, Name = name }));
        return await Places(id, placeId);
    }

    [HttpDelete("subplaces/{placeId:long}")]
    public async Task<object> RemovePlace(long id, long placeId)
    {
        var (me, _) = await Own(id);
        store.Change(id, me.Id, $"Removed place {placeId}", d =>
        {
            if (d.Places.RemoveAll(p => p.PlaceId == placeId) == 0) throw ApiException.NotFound("No such place.");
        });
        store.ChangeShared(d => d.SubPlaces.Remove(placeId));
        foreach (var job in jobs.All(placeId)) jobs.Shutdown(placeId, job.Id);
        return await Places(id);
    }

    
    async Task<byte[]> AsXml(byte[] bytes)
    {
        if (bytes.Length < 8 || !bytes.AsSpan(0, 8).SequenceEqual("<roblox!"u8)) return bytes;
        var client = http.CreateClient("cdn"); client.Timeout = TimeSpan.FromMinutes(10); client.MaxResponseContentBufferSize = int.MaxValue;
        var url = (config["Render:Url"] ?? "http://127.0.0.1:5098").TrimEnd('/') + "/v1/convert-place";
        try
        {
            using var answer = await client.PostAsync(url, new ByteArrayContent(bytes));
            if (answer.IsSuccessStatusCode) return await answer.Content.ReadAsByteArrayAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
        throw ApiException.BadRequest(5, "That .rbxl file could not be converted.");
    }

    
    [HttpPost("places")]
    [RequestSizeLimit(MaxPlaceBytes + 65536), RequestFormLimits(MultipartBodyLengthLimit = MaxPlaceBytes + 65536)]
    public async Task<object> Publish(long id, IFormFile? file, [FromQuery] long? placeId = null)
    {
        var (me, game) = await Own(id);
        var sub = placeId is { } wanted && wanted != game.RootPlaceId ? wanted : (long?)null;
        var data = store.Read(id);
        var part = sub is null ? null : data.Places.FirstOrDefault(p => p.PlaceId == sub) ?? throw ApiException.NotFound("No such place.");
        if (file is null || file.Length is 0 or > MaxPlaceBytes) throw ApiException.BadRequest(4, "Choose a .rbxl or .rbxlx file of up to 200 MB.");
        var memory = new MemoryStream(); await file.CopyToAsync(memory);
        var place = await AsXml(memory.ToArray());
        try
        {
            using var check = new MemoryStream(place);
            using var xml = XmlReader.Create(check, new XmlReaderSettings { Async = true, DtdProcessing = DtdProcessing.Prohibit });
            await xml.MoveToContentAsync();
            if (xml.Name != "roblox") throw ApiException.BadRequest(5, "That is not a place file.");
            var services = new HashSet<string>();
            while (await xml.ReadAsync())
                if (xml is { NodeType: XmlNodeType.Element, Name: "Item", Depth: 1 } && xml.GetAttribute("class") is { } cls) services.Add(cls);
            
            if (!services.Contains("Workspace") || !services.Contains("ReplicatedStorage"))
                throw ApiException.BadRequest(5, "The place file needs its Workspace and ReplicatedStorage services.");
        }
        catch (XmlException) { throw ApiException.BadRequest(5, "That is not a readable place file."); }
        var number = (part?.Versions ?? data.Versions).Select(v => v.Number).DefaultIfEmpty(0).Max() + 1;
        var path = sub is { } s ? store.PlaceFile(id, s, number) : store.PlaceFile(id, number);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await System.IO.File.WriteAllBytesAsync(path, place);
        store.Change(id, me.Id, $"Published version {number}" + (part is null ? "" : $" of {part.Name}"), d =>
        {
            var version = new PlaceVersion { Number = number, Bytes = file.Length, UserId = me.Id };
            if (sub is null) { d.Versions.Add(version); d.Published = number; }
            else { var p = d.Places.First(x => x.PlaceId == sub); p.Versions.Add(version); p.Published = number; }
        });
        game.UpdatedAt = DateTime.UtcNow; await db.SaveChangesAsync();
        return await Places(id, sub);
    }

    [HttpPost("places/{number:int}/publish")]
    public async Task<object> Restore(long id, int number, [FromQuery] long? placeId = null)
    {
        var (me, game) = await Own(id);
        store.Change(id, me.Id, $"Restored version {number}", d =>
        {
            var part = placeId is { } w && w != game.RootPlaceId ? d.Places.FirstOrDefault(p => p.PlaceId == w) ?? throw ApiException.NotFound("No such place.") : null;
            if ((part?.Versions ?? d.Versions).All(v => v.Number != number)) throw ApiException.NotFound("No such version.");
            if (part is null) d.Published = number; else part.Published = number;
        });
        return await Places(id, placeId);
    }

    [HttpGet("places/{number:int}/file")]
    public async Task<IActionResult> Download(long id, int number, [FromQuery] long? placeId = null)
    {
        var (_, game) = await Own(id);
        
        var path = placeId is { } w && w != game.RootPlaceId ? store.PlaceFile(id, w, number) : store.PlaceFile(id, number);
        return System.IO.File.Exists(path) ? PhysicalFile(path, "application/xml", $"place-{placeId ?? game.RootPlaceId}-v{number}.rbxlx") : NotFound();
    }

    
    [HttpPut("private-servers")]
    public async Task<object> SetPrivateServers(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var on = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.True;
        store.Change(id, me.Id, on ? "Enabled private servers" : "Disabled private servers", d => d.PrivateServers = on);
        return await Places(id);
    }

    

    static List<Product> Kind(ExperienceData d, string kind) => kind == "game-passes" ? d.GamePasses : d.DeveloperProducts;

    [HttpGet("{kind:regex(^(game-passes|developer-products)$)}")]
    public async Task<object> Products(long id, string kind)
    {
        await Own(id);
        return new { items = Kind(store.Read(id), kind) };
    }

    static void ApplyProduct(Product p, JsonElement body)
    {
        p.Name = Text(body, "name", 50, required: true);
        p.Description = Text(body, "description", 1000);
        p.Price = body.TryGetProperty("price", out var price) && price.ValueKind == JsonValueKind.Number && price.TryGetInt64(out var n) && n is >= 0 and <= 1_000_000_000
            ? n : throw ApiException.BadRequest(6, "The price must be a whole number of Robux.");
        p.ForSale = body.TryGetProperty("forSale", out var sale) && sale.ValueKind == JsonValueKind.True;
    }

    [HttpPost("{kind:regex(^(game-passes|developer-products)$)}")]
    public async Task<object> CreateProduct(long id, string kind, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var product = new Product();
        ApplyProduct(product, body);
        store.Change(id, me.Id, $"Created {product.Name}", d =>
        {
            var list = Kind(d, kind);
            if (list.Count >= MaxEntries) throw ApiException.Conflict(7, "The limit is 100.");
            
            product.Id = id * 100_000 + (kind == "game-passes" ? 0 : 50_000) + list.Select(p => p.Id % 50_000).DefaultIfEmpty(0).Max() + 1;
            list.Add(product);
        });
        return product;
    }

    [HttpPatch("{kind:regex(^(game-passes|developer-products)$)}/{productId:long}")]
    public async Task<object> UpdateProduct(long id, string kind, long productId, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        Product? product = null;
        store.Change(id, me.Id, $"Updated product {productId}", d =>
        {
            product = Kind(d, kind).FirstOrDefault(p => p.Id == productId) ?? throw ApiException.NotFound("Not found.");
            ApplyProduct(product, body);
        });
        return product!;
    }

    

    [HttpGet("badges")]
    public async Task<object> Badges(long id)
    {
        await Own(id);
        var rows = await db.Badges.AsNoTracking().Where(b => b.UniverseId == id).OrderBy(b => b.Id).ToListAsync();
        var ids = rows.Select(b => b.Id).ToList();
        var awarded = await db.UserBadges.Where(u => ids.Contains(u.BadgeId)).GroupBy(u => u.BadgeId).ToDictionaryAsync(g => g.Key, g => g.Count());
        return new { items = rows.Select(b => new { id = b.Id, name = b.Name, description = b.Description, enabled = b.IsEnabled, awarded = awarded.GetValueOrDefault(b.Id) }) };
    }

    static void ApplyBadge(Badge b, JsonElement body)
    {
        b.Name = Text(body, "name", 50, required: true);
        b.Description = Text(body, "description", 1000);
        b.IsEnabled = !(body.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.False);
        b.UpdatedAt = DateTime.UtcNow;
    }

    [HttpPost("badges")]
    public async Task<object> CreateBadge(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        if (await db.Badges.CountAsync(b => b.UniverseId == id) >= MaxEntries) throw ApiException.Conflict(7, "The limit is 100.");
        var badge = new Badge { UniverseId = id };
        ApplyBadge(badge, body);
        db.Badges.Add(badge); await db.SaveChangesAsync();
        store.Change(id, me.Id, $"Created badge {badge.Name}", _ => { });
        return await Badges(id);
    }

    [HttpPatch("badges/{badgeId:long}")]
    public async Task<object> UpdateBadge(long id, long badgeId, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var badge = await db.Badges.FirstOrDefaultAsync(b => b.Id == badgeId && b.UniverseId == id) ?? throw ApiException.NotFound("Badge not found.");
        ApplyBadge(badge, body); await db.SaveChangesAsync();
        store.Change(id, me.Id, $"Updated badge {badge.Name}", _ => { });
        return await Badges(id);
    }

    

    [HttpGet("servers")]
    public async Task<object> Servers(long id)
    {
        var (_, game) = await Own(id);
        var places = new[] { game.RootPlaceId }.Concat(store.Read(id).Places.Select(p => p.PlaceId));
        var live = places.SelectMany(jobs.All).ToList();
        var names = await Names(live.SelectMany(j => j.Players));
        return new
        {
            items = live.Select(j => new
            {
                jobId = j.Id, port = j.Port, ready = GameJobs.Listening(j.Port), started = j.Started,
                players = j.Players.Select(p => new { id = p, name = names.GetValueOrDefault(p) ?? p.ToString() }), maxPlayers = game.MaxPlayers,
            }),
        };
    }

    [HttpPost("servers/{jobId:guid}/shutdown")]
    public async Task<object> Shutdown(long id, Guid jobId)
    {
        var (me, game) = await Own(id);
        var places = new[] { game.RootPlaceId }.Concat(store.Read(id).Places.Select(p => p.PlaceId));
        if (!places.Any(p => jobs.Shutdown(p, jobId))) throw ApiException.Conflict(8, "That server cannot be shut down from here.");
        store.Change(id, me.Id, $"Shut down server {jobId}", _ => { });
        return await Servers(id);
    }

    

    [HttpGet("audience")]
    public async Task<object> Audience(long id)
    {
        await Own(id);
        var plays = db.ExperiencePlays.AsNoTracking().Where(p => p.ExperienceId == id);
        var players = await plays.CountAsync();
        var seconds = await plays.SumAsync(p => (long?)p.SecondsPlayed) ?? 0;
        var recent = await plays.OrderByDescending(p => p.LastPlayedAt).Take(50).ToListAsync();
        var names = await Names(recent.Select(p => p.UserId));
        return new
        {
            players, averageSeconds = players == 0 ? 0 : seconds / players,
            favorites = await db.ExperienceFavorites.CountAsync(f => f.ExperienceId == id),
            followers = await db.ExperienceFollows.CountAsync(f => f.ExperienceId == id),
            upVotes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == id && v.Up),
            downVotes = await db.ExperienceVotes.CountAsync(v => v.ExperienceId == id && !v.Up),
            recent = recent.Select(p => new { id = p.UserId, name = names.GetValueOrDefault(p.UserId), lastPlayed = p.LastPlayedAt, seconds = p.SecondsPlayed }),
        };
    }

    [HttpGet("activity")]
    public async Task<object> History(long id)
    {
        await Own(id);
        var rows = store.Read(id).Activity;
        var names = await Names(rows.Select(a => a.UserId));
        return new { items = rows.Select(a => new { at = a.At, user = names.GetValueOrDefault(a.UserId), action = a.Action }) };
    }

    

    [HttpGet("bans")]
    public async Task<object> Bans(long id)
    {
        await Own(id);
        var rows = store.Read(id).Bans;
        var names = await Names(rows.Select(b => b.UserId));
        return new { items = rows.Select(b => new { userId = b.UserId, name = names.GetValueOrDefault(b.UserId), reason = b.Reason, created = b.Created, expires = b.Expires }) };
    }

    
    [HttpPost("bans")]
    public async Task<object> Ban(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        var name = Text(body, "username", 20, required: true).ToLower();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username.ToLower() == name) ?? throw ApiException.NotFound("No user has that name.");
        if (user.Id == me.Id) throw ApiException.BadRequest(9, "You cannot ban yourself.");
        var days = body.TryGetProperty("days", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetInt32(out var n) && n is >= 0 and <= 3650 ? n : 0;
        var reason = Text(body, "reason", 400);
        store.Change(id, me.Id, $"Banned {user.Username}", data =>
        {
            data.Bans.RemoveAll(b => b.UserId == user.Id);
            data.Bans.Add(new Ban { UserId = user.Id, Reason = reason, Expires = days == 0 ? null : DateTime.UtcNow.AddDays(days) });
        });
        return await Bans(id);
    }

    [HttpDelete("bans/{userId:long}")]
    public async Task<object> Unban(long id, long userId)
    {
        var (me, _) = await Own(id);
        store.Change(id, me.Id, $"Unbanned user {userId}", d => d.Bans.RemoveAll(b => b.UserId == userId));
        return await Bans(id);
    }

    

    [HttpGet("social-links")]
    public async Task<object> Links(long id)
    {
        await Own(id);
        return new { items = store.Read(id).SocialLinks };
    }

    [HttpPut("social-links")]
    public async Task<object> SaveLinks(long id, [FromBody] JsonElement body)
    {
        var (me, _) = await Own(id);
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > 5)
            throw ApiException.BadRequest(10, "Up to five links.");
        var links = items.EnumerateArray().Select(item =>
        {
            var url = Text(item, "url", 200, required: true);
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) throw ApiException.BadRequest(11, "Links must start with https://.");
            return new SocialEntry { Title = Text(item, "title", 50, required: true), Url = uri.AbsoluteUri };
        }).ToList();
        store.Change(id, me.Id, "Updated social links", d => d.SocialLinks = links);
        return await Links(id);
    }
}
