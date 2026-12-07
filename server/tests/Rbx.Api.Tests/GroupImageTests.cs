using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Site;

namespace Rbx.Api.Tests;

public class GroupImageProbeTests
{
    public static byte[] Png(int w, int h)
    {
        var b = new byte[40];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(16), w); BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(20), h);
        return b;
    }

    static byte[] Jpeg(int w, int h)
    {
        var b = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 0, 0, 0xFF, 0xC0, 0, 11, 8 };
        b.AddRange([(byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 3, 0, 0, 0, 0]);
        return b.ToArray();
    }

    [Fact]
    public void Type_and_size_come_from_the_file_header()
    {
        Assert.Equal(new GroupImageStore.Probe(".png", "image/png", 720, 228), GroupImageStore.Inspect(Png(720, 228)));
        Assert.Equal(new GroupImageStore.Probe(".jpg", "image/jpeg", 1440, 456), GroupImageStore.Inspect(Jpeg(1440, 456)));
        Assert.Null(GroupImageStore.Inspect("GIF89a not allowed"u8.ToArray()));
        Assert.Null(GroupImageStore.Inspect("<svg/>"u8.ToArray()));
    }
}

[Collection("db")]
public class GroupImageTests(TestApp app) : CommerceBase(app)
{
    static MultipartFormDataContent Form(string name, byte[]? cover)
    {
        var f = new MultipartFormDataContent { { new StringContent(name), "name" }, { new StringContent("d"), "description" }, { new StringContent("true"), "publicGroup" } };
        if (cover is not null) { var c = new ByteArrayContent(cover); c.Headers.ContentType = new MediaTypeHeaderValue("image/png"); f.Add(c, "coverPhoto", "c.png"); }
        return f;
    }

    [Fact]
    public async Task Cover_photo_is_required_checked_before_charging_and_served_only_after_approval()
    {
        var c = App.NewClient(); var me = await c.SignUp("ImgOwner");
        await App.WithDb(db => db.Users.Where(u => u.Id == me).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, 500)));
        Assert.Equal(33, await Client.ErrorCode(await c.SendContent(HttpMethod.Post, "/_h/groups/v1/groups/create", Form("Bad Cover Group", GroupImageProbeTests.Png(300, 300)))));
        await App.WithDb(async db => Assert.Equal(500, await db.Users.Where(u => u.Id == me).Select(u => u.Robux).FirstAsync())); // nothing charged
        Assert.Equal(30, await Client.ErrorCode(await c.SendContent(HttpMethod.Post, "/_h/groups/v1/groups/create", Form("No Cover Group", null))));

        var ok = await c.SendContent(HttpMethod.Post, "/_h/groups/v1/groups/create", Form("Cover Group", GroupImageProbeTests.Png(720, 228)));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var gid = (await Client.Json(ok)).GetProperty("id").GetInt64();
        GroupImage img = null!;
        await App.WithDb(async db => img = await db.GroupImages.SingleAsync(x => x.GroupId == gid));
        Assert.Equal((GroupImageKind.Cover, ReviewStatus.Pending, 720, 228), (img.Kind, img.Status, img.Width, img.Height));
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get("/group-images/" + img.FileName)).StatusCode); // pending: not served

        await App.WithDb(async db => Assert.True(await OperatorCommands.ReviewGroupImageAsync(db, img.Id, approve: true)));
        var served = await c.Get("/group-images/" + img.FileName);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/png", served.Content.Headers.ContentType!.MediaType);
    }
}
