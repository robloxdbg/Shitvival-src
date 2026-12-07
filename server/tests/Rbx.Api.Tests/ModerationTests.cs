using System.Net;
using System.Text.Json;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class ModerationTests(TestApp app) : CommerceBase(app)
{
    [Theory]
    [InlineData(ModerationKind.Warning, 0, "Warn", true)]
    [InlineData(ModerationKind.Ban, 2, "Ban", false)]
    [InlineData(ModerationKind.Ban, 7, "Ban 7 Days", false)]
    [InlineData(ModerationKind.Ban, -2, "Ban", true)]
    [InlineData(ModerationKind.Terminate, 0, "Delete", false)]
    public async Task Moderated_accounts_can_view_their_notice_and_reactivate_when_eligible(
        ModerationKind kind, int days, string description, bool eligible)
    {
        var player = App.NewClient();
        var playerId = await player.SignUp("RestrictedUser");
        var other = App.NewClient();
        await other.SignUp("OtherUser");
        var start = DateTime.UtcNow.AddDays(days < 0 ? -3 : 0);
        await App.WithDb(async db =>
        {
            db.ModerationActions.Add(new ModerationAction
            {
                UserId = playerId,
                Kind = kind,
                CreatedAt = start,
                EndsAt = kind == ModerationKind.Ban ? start.AddDays(Math.Abs(days)) : null,
                Reason = "Test reason",
                Note = "Test moderator note",
                OffensiveItem = "Test evidence",
            });
            await db.SaveChangesAsync();
        });

        var initial = await player.Get("/home");
        Assert.Equal(HttpStatusCode.Redirect, initial.StatusCode);
        Assert.Equal("/not-approved", initial.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Forbidden, (await player.Get("/_h/users/v1/users/authenticated")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await player.Post("/_h/auth/v1/authentication-ticket/")).StatusCode);

        var page = await player.Get("/not-approved");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.True(page.Headers.CacheControl?.NoStore);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("id=\"not-approved-page-web-app\"", html);
        Assert.Contains($"data-userid=\"{playerId}\"", html);
        Assert.Contains("/brand/brand.css", html);
        Assert.Equal(HttpStatusCode.OK, (await player.Get("/brand/brand.css")).StatusCode);
        Assert.Contains("id=\"places-list-web-app\"", html);
        Assert.DoesNotContain("data-scroll-locked", html);

        var v2 = await Client.Json(await player.Get("/_h/usermoderation/v2/not-approved"));
        Assert.Equal(1, v2.GetProperty("restriction").GetProperty("source").GetInt32());
        var notice = await Client.Json(await player.Get("/_h/usermoderation/v1/not-approved"));
        Assert.Equal(playerId, notice.GetProperty("punishedUserId").GetInt64());
        Assert.Equal(description, notice.GetProperty("punishmentTypeDescription").GetString());
        Assert.Equal(eligible, notice.GetProperty("canReactivate").GetBoolean());
        Assert.Equal("Test evidence", notice.GetProperty("badUtterances")[0].GetProperty("utteranceText").GetString());

        var unrelated = await Client.Json(await other.Get("/_h/usermoderation/v2/not-approved"));
        Assert.Equal(JsonValueKind.Null, unrelated.GetProperty("restriction").ValueKind);
        Assert.Equal(HttpStatusCode.Unauthorized, (await App.NewClient().Get("/_h/usermoderation/v1/not-approved")).StatusCode);

        const string reactivate = "/_h/usermoderation/v1/not-approved/reactivate";
        Assert.Equal(HttpStatusCode.Forbidden, (await player.Post(reactivate, csrf: false)).StatusCode);
        Assert.Equal(eligible ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await player.Post(reactivate)).StatusCode);
        Assert.Equal(eligible ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            (await player.Get("/_h/users/v1/users/authenticated")).StatusCode);
    }
}
