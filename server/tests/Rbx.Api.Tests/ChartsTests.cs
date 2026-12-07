using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class ChartsTests(TestApp app) : CommerceBase(app)
{
    static List<string?> Names(System.Text.Json.JsonElement sorts) => sorts.EnumerateArray().Select(s => s.GetProperty("sortDisplayName").GetString()).ToList();

    [Fact]
    public async Task Rows_come_from_the_archived_catalogue_and_fill_from_our_data()
    {
        var c = App.NewClient(); var me = await c.SignUp("ChartsUser");
        await App.WithDb(async db =>
        {
            await OperatorCommands.ImportExperiencesAsync(db, [new("Quiet", "d", "User", me, Genre: "Puzzle"), new("Busy", "d", "User", me)], RowSource.DevFixture);
            await db.Experiences.Where(e => e.Name == "Busy").ExecuteUpdateAsync(s => s.SetProperty(e => e.Visits, 500));
        });
        var first = await Client.Json(await c.Get("/_h/apis/explore-api/v1/get-sorts"));
        // archived order; rows without data (Top Trending, Fun with Friends, Top Earning, ...) are left out
        Assert.Equal(["Popular on:", "Up-and-Coming", "Most Popular", "Trending in Puzzle"], Names(first.GetProperty("sorts")));
        Assert.Equal("Pills", first.GetProperty("sorts")[0].GetProperty("treatmentType").GetString());
        var mostPopular = first.GetProperty("sorts")[2];
        Assert.Equal("Most_engaging_V4", mostPopular.GetProperty("sortId").GetString());
        Assert.Equal("Busy", mostPopular.GetProperty("games")[0].GetProperty("name").GetString());
        Assert.StartsWith("Top experiences sorted by daily users", mostPopular.GetProperty("topicLayoutData").GetProperty("infoText").GetString());

        await App.WithDb(async db =>
        {
            var quiet = await db.Experiences.FirstAsync(e => e.Name == "Quiet");
            db.ExperienceVotes.Add(new ExperienceVote { ExperienceId = quiet.Id, UserId = me, Up = true });
            db.ExperiencePlays.Add(new ExperiencePlay { ExperienceId = quiet.Id, UserId = me });
            await db.SaveChangesAsync();
        });
        var all = Names((await Client.Json(await c.Get("/_h/apis/explore-api/v1/get-sorts"))).GetProperty("sorts"));
        Assert.Equal(["Popular on:", "Top Trending", "Up-and-Coming", "Most Popular", "Top Rated", "Trending in Puzzle"], all);

        var page = await Client.Json(await c.Get("/_h/apis/explore-api/v1/get-sort-content?sortId=Most_engaging_V4"));
        Assert.Equal(2, page.GetProperty("games").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await c.Get("/_h/apis/explore-api/v1/get-sort-content?sortId=Top_Earning_L7RS_V4")).StatusCode);

        var d = await c.Get("/discover");
        Assert.Equal(HttpStatusCode.Redirect, d.StatusCode);
        Assert.Equal("/charts", d.Headers.Location!.OriginalString);
    }
}
