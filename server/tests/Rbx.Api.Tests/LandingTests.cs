using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class LandingTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Landing_lists_our_games_only_and_answers_genre_picks_as_protobuf()
    {
        var a = App.NewClient(); var me = await a.SignUp("LandingOwner");
        await App.WithDb(async db =>
        {
            await OperatorCommands.ImportExperiencesAsync(db, [new("Our Obby Course", "d", "User", me)], RowSource.DevFixture);
            await db.Experiences.Where(e => e.CreatorTargetId == me).ExecuteUpdateAsync(s => s.SetProperty(e => e.Genre, "Obby & Platformer"));
        });
        var anon = App.NewClient();
        var html = await (await anon.Get("/")).Content.ReadAsStringAsync();
        var json = Regex.Match(html, @"<script id=""landing-page-api-response"" type=""application/json"">(.*?)</script>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("Our Obby Course", json);
        Assert.DoesNotContain("Dress To Impress", json); // the captured page's roblox.com games are never served
        Assert.DoesNotContain("previewVideoId\":\"\"", json); // an empty id makes the client reject the whole layout

        var r = await anon.Get("/_h/apis/landing-page-api/pre-auth-landing?pageEntryIdentifier=vertical_feed&feedEntryIdentifier=option-selector-sort&selectedOptions=platformer");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/x-protobuf", r.Content.Headers.ContentType?.MediaType);
        var bin = await r.Content.ReadAsByteArrayAsync();
        Assert.Contains("Our Obby Course", System.Text.Encoding.UTF8.GetString(bin));
    }

    [Fact]
    public async Task Landing_media_is_served_from_local_copies()
    {
        var c = App.NewClient();
        var v2 = await Client.Json(await c.Get("/_h/assetdelivery/v2/asset?Id=125124081670923&ContentRepresentationPriorityList=x"));
        var loc = new Uri(v2.GetProperty("locations")[0].GetProperty("location").GetString()!);
        Assert.Equal("/landing-assets/125124081670923/master.m3u8", loc.AbsolutePath);
        var master = await (await c.Get(loc.AbsolutePath)).Content.ReadAsStringAsync();
        Assert.StartsWith("#EXTM3U", master);
        Assert.DoesNotContain("__token__", master);

        var v1 = await c.Get("/_h/assetdelivery/v1/asset?id=89210221517873");
        Assert.Equal(HttpStatusCode.Redirect, v1.StatusCode);
        Assert.Equal("/landing-assets/89210221517873/image.png", v1.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get("/_h/assetdelivery/v1/asset?id=1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get("/landing-assets/1/..%2F..%2Fx.png")).StatusCode);
    }
}
