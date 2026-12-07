using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Site;

namespace Rbx.Api.Tests;

public class GameFormattingTests
{
    [Theory]
    [InlineData("Studio NOS Jeugdjournaal", "Studio-NOS-Jeugdjournaal")]
    [InlineData("Bob's  Obby!!", "Bobs-Obby")]
    [InlineData("???", "unnamed")]
    public void Slug_matches_robloxs_seo_name(string name, string slug) => Assert.Equal(slug, GamePageController.Slug(name));

    [Theory] // archived partials: 527, 3,529, 41K+, 419K+, 1M+
    [InlineData(527, "527")]
    [InlineData(3529, "3,529")]
    [InlineData(41616, "41K+")]
    [InlineData(419895, "419K+")]
    [InlineData(1571130, "1M+")]
    public void Vote_counts_are_formatted_like_the_archived_voting_panel(long n, string text) => Assert.Equal(text, GamePageController.VoteText(n));
}

[Collection("db")]
public class GamesTests(TestApp app) : CommerceBase(app)
{
    async Task<(Client C, long UserId, long Universe, long Place)> Game(string user, bool isPublic = true)
    {
        var c = App.NewClient(); var me = await c.SignUp(user);
        long u = 0, p = 0;
        await App.WithDb(async db =>
        {
            await OperatorCommands.ImportExperiencesAsync(db, [new($"{user} Game", "desc", "User", me, isPublic)], RowSource.DevFixture);
            var e = await db.Experiences.FirstAsync(x => x.CreatorTargetId == me);
            (u, p) = (e.Id, e.RootPlaceId);
        });
        return (c, me, u, p);
    }

    [Fact]
    public async Task Game_details_playability_and_private_visibility()
    {
        var (c, me, u, p) = await Game("GameOwner1");
        var d = (await Client.Json(await c.Get($"/_h/games/v1/games?universeIds={u}"))).GetProperty("data")[0];
        Assert.Equal(p, d.GetProperty("rootPlaceId").GetInt64());
        Assert.Equal("GameOwner1", d.GetProperty("creator").GetProperty("name").GetString());
        Assert.True((await Client.Json(await c.Get($"/_h/games/v1/games/multiget-playability-status?universeIds={u}")))[0].GetProperty("isPlayable").GetBoolean());

        var (oc, _, pu, pp) = await Game("GameOwner2", isPublic: false);
        var other = App.NewClient(); await other.SignUp("GameViewer2");
        Assert.Equal(0, (await Client.Json(await other.Get($"/_h/games/v1/games?universeIds={pu}"))).GetProperty("data").GetArrayLength());
        Assert.Equal(1, (await Client.Json(await oc.Get($"/_h/games/v1/games?universeIds={pu}"))).GetProperty("data").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await other.Get($"/games/votingservice/{pp}")).StatusCode);
    }

    [Fact]
    public async Task Voting_requires_a_play_and_favorites_and_follows_toggle()
    {
        var (c, me, u, p) = await Game("GameVoter");
        var noPlay = await Client.Json(await c.Post($"/voting/vote?assetId={p}&vote=true"));
        Assert.False(noPlay.GetProperty("Success").GetBoolean());
        Assert.Equal("PlayGame", noPlay.GetProperty("ModalType").GetString());

        await App.WithDb(async db => { db.ExperiencePlays.Add(new ExperiencePlay { UserId = me, ExperienceId = u }); await db.SaveChangesAsync(); });
        var ok = await Client.Json(await c.Post($"/voting/vote?assetId={p}&vote=true"));
        Assert.True(ok.GetProperty("Success").GetBoolean());
        Assert.Equal(1, ok.GetProperty("Model").GetProperty("UpVotes").GetInt32());
        var partial = await (await c.Get($"/games/votingservice/{p}")).Content.ReadAsStringAsync();
        Assert.Contains("class=\"users-vote has-voted\"", partial);
        Assert.Contains("class=\"icon-like selected\"", partial);
        Assert.False((await Client.Json(await c.Post($"/voting/vote?assetId={p}&vote=null"))).GetProperty("Model").GetProperty("UserVote").ValueKind == System.Text.Json.JsonValueKind.True);

        Assert.True((await Client.Json(await c.PostForm("/favorite/toggle", new() { ["assetID"] = p.ToString() }))).GetProperty("success").GetBoolean());
        Assert.Equal(1, (await Client.Json(await c.Get($"/_h/games/v1/games/{u}/favorites/count"))).GetProperty("favoritesCount").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await c.Post($"/_h/followings/v1/users/{me}/universes/{u}")).StatusCode);
        Assert.True((await Client.Json(await c.Get($"/_h/followings/v1/users/{me}/universes/{u}/status"))).GetProperty("IsFollowing").GetBoolean());

        var t = await c.Post("/_h/auth/v1/authentication-ticket/");
        Assert.True(t.Headers.TryGetValues("RBX-Authentication-Ticket", out var tk) && tk.Single().Length == 64);
    }
}
