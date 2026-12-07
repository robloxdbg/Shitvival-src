using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// Creator Hub management of an experience's thumbnails (images and YouTube videos), and the image files themselves.
[ApiController]
public class GameMediaController(AppDb db, GameMediaStore store) : ControllerBase
{
    const string P = "/creator-hub/api/projects/{id:long}/media";

    async Task<Experience> Own(long id)
    {
        var me = HttpContext.RequireUser();
        return await db.Experiences.FirstOrDefaultAsync(e => e.Id == id && e.CreatorType == CreatorType.User && e.CreatorTargetId == me.Id)
            ?? throw ApiException.NotFound("Experience not found.");
    }

    static object Item(GameMedia m) => new
    {
        id = m.Id,
        type = m.Kind == GameMediaKind.Image ? "image" : "youtube",
        imageUrl = GameMediaStore.ImageUrl(m),
        videoId = m.VideoId,
        title = m.Title,
        position = m.Position,
    };

    async Task<object> List(long experienceId) => new
    {
        items = (await GameMediaStore.ForAsync(db, experienceId)).Select(Item),
        max = GameMediaStore.MaxItems,
    };

    [HttpGet(P)]
    public async Task<object> Get(long id) => await List((await Own(id)).Id);

    [HttpPost(P + "/images")]
    [RequestSizeLimit(GroupImageStore.MaxBytes + 65536)]
    public async Task<object> AddImage(long id, [FromForm] string? title, IFormFile? file)
    {
        var e = await Own(id);
        if (file is null) throw ApiException.BadRequest(41, "Choose a PNG or JPEG image.");
        await store.StoreImageAsync(db, e.Id, HttpContext.RequireUser().Id, file, title);
        return await List(e.Id);
    }

    public record VideoRequest(string? Url, string? Title);

    [HttpPost(P + "/videos")]
    public async Task<object> AddVideo(long id, [FromBody] VideoRequest req)
    {
        var e = await Own(id);
        await store.AddVideoAsync(db, e.Id, HttpContext.RequireUser().Id, req.Url, req.Title);
        return await List(e.Id);
    }

    // Body: { "ids": [mediaId, ...] } in the new order; ids not listed keep their relative order after the listed ones.
    [HttpPut(P + "/order")]
    public async Task<object> Order(long id, [FromBody] JsonElement body)
    {
        var e = await Own(id);
        var order = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("ids", out var ids) && ids.ValueKind == JsonValueKind.Array
            ? ids.EnumerateArray().Select(x => JsonIds.Id(x) ?? 0L).ToList() : throw ApiException.BadRequest(1, "Invalid request.");
        var rows = await db.GameMedia.Where(m => m.ExperienceId == e.Id).OrderBy(m => m.Position).ThenBy(m => m.Id).ToListAsync();
        var sorted = rows.OrderBy(m => order.IndexOf(m.Id) is var i && i >= 0 ? i : int.MaxValue).ToList();
        for (var i = 0; i < sorted.Count; i++) sorted[i].Position = i;
        await db.SaveChangesAsync();
        return await List(e.Id);
    }

    [HttpDelete(P + "/{mediaId:long}")]
    public async Task<object> Delete(long id, long mediaId)
    {
        var e = await Own(id);
        var m = await db.GameMedia.FirstOrDefaultAsync(x => x.Id == mediaId && x.ExperienceId == e.Id) ?? throw ApiException.NotFound("Thumbnail not found.");
        db.GameMedia.Remove(m);
        await db.SaveChangesAsync();
        store.DeleteFile(m);
        return await List(e.Id);
    }

    [HttpGet("/game-media/{file:regex(^[[0-9a-f]]{{32}}\\.(png|jpg)$)}")]
    public async Task<IActionResult> Image(string file)
    {
        var m = await db.GameMedia.AsNoTracking().FirstOrDefaultAsync(x => x.FileName == file);
        var path = Path.Combine(store.Dir, file);
        if (m is null || !System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = "public, max-age=3600";
        return PhysicalFile(path, m.ContentType ?? "application/octet-stream");
    }
}
