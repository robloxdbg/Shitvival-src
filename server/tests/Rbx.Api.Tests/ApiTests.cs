using System.Net;
using Rbx.Api.Controllers;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[CollectionDefinition("db", DisableParallelization = true)]
public class DbCollection : ICollectionFixture<TestApp>;

[Collection("db")]
public class AuthTests(TestApp app) : IAsyncLifetime
{
    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Signup_sets_session_and_authenticated_returns_user()
    {
        var c = app.NewClient();
        var id = await c.SignUp("Builder_Bob");
        var r = await c.Get("/v1/users/authenticated");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(id, (await Client.Json(r)).GetProperty("id").GetInt64());
    }

    [Theory]
    [InlineData("ab")] [InlineData("_lead")] [InlineData("trail_")] [InlineData("two_under_s")] [InlineData("has space")] [InlineData("waytoolongusername123")]
    public async Task Signup_rejects_invalid_usernames(string name)
    {
        var r = await app.NewClient().Post("/v1/signup", new { username = name, password = "correct-horse-1", birthday = "2000-01-01", inviteKey = await app.CreateInviteAsync() });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(5, await Client.ErrorCode(r));
    }

    [Fact]
    public async Task Signup_rejects_short_password_duplicate_name_and_future_birthday()
    {
        var c = app.NewClient();
        Assert.Equal(7, await Client.ErrorCode(await c.Post("/v1/signup", new { username = "Alpha", password = "short", birthday = "2000-01-01" })));
        await c.SignUp("Alpha");
        Assert.Equal(6, await Client.ErrorCode(await app.NewClient().Post("/v1/signup", new { username = "alpha", password = "correct-horse-1", birthday = "2000-01-01", inviteKey = await app.CreateInviteAsync() })));
        Assert.Equal(4, await Client.ErrorCode(await app.NewClient().Post("/v1/signup", new { username = "Beta", password = "correct-horse-1", birthday = "2999-01-01" })));
        Assert.Equal(5, await Client.ErrorCode(await app.NewClient().Post("/v1/signup", new { username = "_bad", password = "correct-horse-1", birthday = "2000-01-01" })));
        Assert.Equal(8, await Client.ErrorCode(await app.NewClient().Post("/v1/signup", new { username = "GammaUser1", password = "GAMMAUSER1", birthday = "2000-01-01" })));
    }

    [Fact]
    public async Task Under13_flag_is_derived_server_side()
    {
        var c = app.NewClient();
        var kidBirth = DateTime.UtcNow.AddYears(-10).ToString("yyyy-MM-dd");
        var id = await c.SignUp("KidUser", birthday: kidBirth);
        await app.WithDb(async db => Assert.True((await db.Users.FindAsync(id))!.IsUnder13));
    }

    [Fact]
    public async Task Password_is_hashed_not_stored_plain()
    {
        var id = await app.NewClient().SignUp("Hashy", "correct-horse-1");
        await app.WithDb(async db => Assert.DoesNotContain("correct-horse-1", (await db.Users.FindAsync(id))!.PasswordHash));
    }

    [Fact]
    public async Task Login_logout_and_wrong_password()
    {
        await app.NewClient().SignUp("LoginGuy", "correct-horse-1");
        var c = app.NewClient();
        var bad = await c.Post("/v2/login", new { ctype = "Username", cvalue = "LoginGuy", password = "wrong-password" });
        Assert.Equal(HttpStatusCode.Forbidden, bad.StatusCode);
        Assert.Equal(1, await Client.ErrorCode(bad));
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/v2/login", new { ctype = "Username", cvalue = "loginguy", password = "correct-horse-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Get("/v1/users/authenticated")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/v2/logout")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.Get("/v1/users/authenticated")).StatusCode);
    }

    [Fact]
    public async Task Login_is_rate_limited_after_repeated_failures()
    {
        await app.NewClient().SignUp("Limited1", "correct-horse-1");
        var c = app.NewClient();
        for (var i = 0; i < 5; i++) await c.Post("/v2/login", new { ctype = "Username", cvalue = "Limited1", password = "nope-nope-nope" });
        var r = await c.Post("/v2/login", new { ctype = "Username", cvalue = "Limited1", password = "correct-horse-1" });
        Assert.Equal((HttpStatusCode)429, r.StatusCode);
    }

    [Fact]
    public async Task Writes_without_csrf_token_get_403_with_token_header()
    {
        var c = app.NewClient();
        await c.SignUp("CsrfUser");
        var r = await c.Post("/v1/description", new { description = "hi" }, csrf: false);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.True(r.Headers.Contains("x-csrf-token"));
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/v1/description", new { description = "hi" })).StatusCode);
    }

    [Fact]
    public async Task Signed_out_writes_are_unauthorized()
    {
        var r = await app.NewClient().Post("/v1/description", new { description = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Session_survives_new_dbcontext_persistence()
    {
        var c = app.NewClient();
        await c.SignUp("Persisted");
        await c.Post("/v1/description", new { description = "stored" });
        await app.WithDb(async db => Assert.Equal("stored", (await db.Users.SingleAsync(u => u.Username == "Persisted")).About));
    }
}

[Collection("db")]
public class SocialTests(TestApp app) : IAsyncLifetime
{
    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Friend_request_accept_and_counts()
    {
        var a = app.NewClient(); var b = app.NewClient();
        var aid = await a.SignUp("Ann"); var bid = await b.SignUp("Ben");
        Assert.Equal(HttpStatusCode.OK, (await a.Post($"/v1/users/{bid}/request-friendship")).StatusCode);
        var reqs = await Client.Json(await b.Get("/v1/my/friends/requests"));
        Assert.Equal(aid, reqs.GetProperty("data")[0].GetProperty("id").GetInt64());
        Assert.Equal(HttpStatusCode.OK, (await b.Post($"/v1/users/{aid}/accept-friend-request")).StatusCode);
        Assert.Equal(1, (await Client.Json(await a.Get($"/v1/users/{aid}/friends/count"))).GetProperty("count").GetInt32());
        var friends = await Client.Json(await b.Get($"/v1/users/{bid}/friends"));
        Assert.Equal("Ann", friends.GetProperty("data")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Mutual_request_becomes_friendship_and_self_request_rejected()
    {
        var a = app.NewClient(); var b = app.NewClient();
        var aid = await a.SignUp("Mutual1"); var bid = await b.SignUp("Mutual2");
        await a.Post($"/v1/users/{bid}/request-friendship");
        await b.Post($"/v1/users/{aid}/request-friendship");
        Assert.Equal(1, (await Client.Json(await a.Get($"/v1/users/{aid}/friends/count"))).GetProperty("count").GetInt32());
        Assert.Equal(7, await Client.ErrorCode(await a.Post($"/v1/users/{aid}/request-friendship")));
    }

    [Fact]
    public async Task Cannot_accept_a_request_that_was_never_sent()
    {
        var a = app.NewClient(); var b = app.NewClient();
        await a.SignUp("NoReqA"); var bid = await b.SignUp("NoReqB");
        Assert.Equal(10, await Client.ErrorCode(await a.Post($"/v1/users/{bid}/accept-friend-request")));
    }

    [Fact]
    public async Task Follow_counts()
    {
        var a = app.NewClient(); var b = app.NewClient();
        var aid = await a.SignUp("Fan1"); var bid = await b.SignUp("Star1");
        await a.Post($"/v1/users/{bid}/follow");
        await a.Post($"/v1/users/{bid}/follow"); // idempotent
        var counts = await Client.Json(await a.Get($"/v1/users/{bid}/profile-counts"));
        Assert.Equal(1, counts.GetProperty("followers").GetInt32());
        Assert.Equal(1, (await Client.Json(await a.Get($"/v1/users/{aid}/profile-counts"))).GetProperty("following").GetInt32());
    }

    [Fact]
    public async Task Player_search_requires_three_characters_and_paginates()
    {
        var c = app.NewClient();
        foreach (var n in new[] { "Searchy1", "Searchy2", "Searchy3", "Other1" }) await app.NewClient().SignUp(n);
        Assert.Equal(5, await Client.ErrorCode(await c.Get("/v1/users/search?keyword=se")));
        var page = await Client.Json(await c.Get("/v1/users/search?keyword=searchy&limit=10"));
        Assert.Equal(3, page.GetProperty("data").GetArrayLength());
        // LIKE wildcards in the keyword are literals, not patterns
        Assert.Equal(0, (await Client.Json(await c.Get("/v1/users/search?keyword=%25%25%25"))).GetProperty("data").GetArrayLength());
    }
}

[Collection("db")]
public class GroupTests(TestApp app) : IAsyncLifetime
{
    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    async Task Grant(long userId, long robux) =>
        await app.WithDb(db => db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, robux)));

    [Fact]
    public async Task Create_group_charges_robux_and_writes_ledger()
    {
        var c = app.NewClient();
        var id = await c.SignUp("Founder");
        Assert.Equal(9, await Client.ErrorCode(await c.Post("/v1/groups/create", new { name = "Broke Group", publicGroup = true })));
        await Grant(id, 150);
        var r = await c.Post("/v1/groups/create", new { name = "Rich Group", description = "d", publicGroup = true });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(50, (await Client.Json(await c.Get($"/v1/users/{id}/currency"))).GetProperty("robux").GetInt64());
        var tx = await Client.Json(await c.Get($"/v2/users/{id}/transactions?transactionType=Purchase"));
        Assert.Equal(-100, tx.GetProperty("data")[0].GetProperty("currency").GetProperty("amount").GetInt64());
    }

    [Fact]
    public async Task Duplicate_group_name_is_rejected_and_refunded()
    {
        var a = app.NewClient(); var b = app.NewClient();
        var aid = await a.SignUp("GrpA"); var bid = await b.SignUp("GrpB");
        await Grant(aid, 100); await Grant(bid, 100);
        await a.Post("/v1/groups/create", new { name = "Same Name" });
        Assert.Equal(1, await Client.ErrorCode(await b.Post("/v1/groups/create", new { name = "same name" })));
        Assert.Equal(100, (await Client.Json(await b.Get($"/v1/users/{bid}/currency"))).GetProperty("robux").GetInt64());
    }

    [Fact]
    public async Task Join_post_wall_leave_and_owner_cannot_leave()
    {
        var owner = app.NewClient(); var joiner = app.NewClient(); var stranger = app.NewClient();
        var oid = await owner.SignUp("Owner1"); var jid = await joiner.SignUp("Joiner1"); await stranger.SignUp("Stranger1");
        await Grant(oid, 100);
        var gid = (await Client.Json(await owner.Post("/v1/groups/create", new { name = "Wall Group" }))).GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.Post($"/v2/groups/{gid}/wall/posts", new { body = "hi" })).StatusCode);
        Assert.False((await Client.Json(await joiner.Post($"/v1/groups/{gid}/users"))).GetProperty("pending").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, (await joiner.Post($"/v1/groups/{gid}/users")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await joiner.Post($"/v2/groups/{gid}/wall/posts", new { body = "hello wall" })).StatusCode);
        var wall = await Client.Json(await stranger.Get($"/v2/groups/{gid}/wall/posts"));
        Assert.Equal("hello wall", wall.GetProperty("data")[0].GetProperty("body").GetString());
        Assert.Equal(2, (await Client.Json(await stranger.Get($"/v1/groups/{gid}"))).GetProperty("memberCount").GetInt32());

        Assert.Equal(17, await Client.ErrorCode(await owner.Delete($"/v1/groups/{gid}/users/{oid}")));
        Assert.Equal(HttpStatusCode.OK, (await joiner.Delete($"/v1/groups/{gid}/users/{jid}")).StatusCode);
    }

    [Fact]
    public async Task Members_cannot_kick_and_owner_can()
    {
        var owner = app.NewClient(); var m1 = app.NewClient(); var m2 = app.NewClient();
        var oid = await owner.SignUp("Boss1"); await m1.SignUp("Peon1"); var m2id = await m2.SignUp("Peon2");
        await Grant(oid, 100);
        var gid = (await Client.Json(await owner.Post("/v1/groups/create", new { name = "Kick Group" }))).GetProperty("id").GetInt64();
        await m1.Post($"/v1/groups/{gid}/users"); await m2.Post($"/v1/groups/{gid}/users");
        Assert.Equal(HttpStatusCode.Forbidden, (await m1.Delete($"/v1/groups/{gid}/users/{m2id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.Delete($"/v1/groups/{gid}/users/{m2id}")).StatusCode);
    }

    [Fact]
    public async Task Manual_approval_group_flow()
    {
        var owner = app.NewClient(); var asker = app.NewClient();
        var oid = await owner.SignUp("Gate1"); var aid = await asker.SignUp("Asker1");
        await Grant(oid, 100);
        var gid = (await Client.Json(await owner.Post("/v1/groups/create", new { name = "Private Club", publicGroup = false }))).GetProperty("id").GetInt64();
        Assert.True((await Client.Json(await asker.Post($"/v1/groups/{gid}/users"))).GetProperty("pending").GetBoolean());
        Assert.True((await Client.Json(await asker.Get($"/v1/groups/{gid}/membership"))).GetProperty("isPendingJoin").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await asker.Get($"/v1/groups/{gid}/join-requests")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.Post($"/v1/groups/{gid}/join-requests/users/{aid}")).StatusCode);
        var role = (await Client.Json(await asker.Get($"/v1/groups/{gid}/membership"))).GetProperty("userRole").GetProperty("role");
        Assert.Equal("Member", role.GetProperty("name").GetString());
    }
}

[Collection("db")]
public class EconomyAndModerationTests(TestApp app) : IAsyncLifetime
{
    public Task InitializeAsync() => app.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Cannot_read_other_users_balance_or_transactions()
    {
        var a = app.NewClient(); var b = app.NewClient();
        await a.SignUp("Private1"); var bid = await b.SignUp("Private2");
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Get($"/v1/users/{bid}/currency")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Get($"/v2/users/{bid}/transactions")).StatusCode);
    }

    [Fact]
    public async Task Ban_notice_and_reactivation_rules()
    {
        var c = app.NewClient();
        var id = await c.SignUp("Naughty1");
        await app.WithDb(async db =>
        {
            db.ModerationActions.Add(new ModerationAction { UserId = id, Kind = ModerationKind.Ban, Reason = "Test", EndsAt = DateTime.UtcNow.AddDays(1) });
            await db.SaveChangesAsync();
        });
        var notice = await Client.Json(await c.Get("/v1/not-approved"));
        Assert.Equal("Ban", notice.GetProperty("punishmentType").GetString());
        Assert.False(notice.GetProperty("canReactivate").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/v1/not-approved/reactivate")).StatusCode);
        Assert.True((await Client.Json(await app.NewClient().Get($"/_h/users/v1/users/{id}"))).GetProperty("isBanned").GetBoolean());

        await app.WithDb(db => db.ModerationActions.ExecuteUpdateAsync(s => s.SetProperty(m => m.EndsAt, DateTime.UtcNow.AddMinutes(-1))));
        Assert.Equal(HttpStatusCode.OK, (await c.Post("/v1/not-approved/reactivate")).StatusCode);
        Assert.Empty((await Client.Json(await c.Get("/v1/not-approved"))).EnumerateObject());
    }

    [Theory]
    [InlineData("2000-01-01", "2000-01-01")]
    [InlineData("2000-01-01T05:00:00.000Z", "2000-01-01")] // form in UTC-5
    [InlineData("1999-12-31T15:00:00.000Z", "2000-01-01")] // form in UTC+9
    [InlineData("nope", null)]
    public void Signup_birthday_accepts_the_2024_forms_timestamp(string input, string? expected) =>
        Assert.Equal(expected, AuthController.ParseBirthday(input)?.ToString("yyyy-MM-dd"));

    [Fact]
    public async Task The_2024_signup_form_flow_works_on_the_auth_host()
    {
        var c = app.NewClient();
        Assert.Equal(0, (await Client.Json(await c.Post("/_h/auth/v1/usernames/validate", new { username = "FormUser1", context = "Signup" }))).GetProperty("code").GetInt32());
        Assert.Equal(5, (await Client.Json(await c.Post("/_h/auth/v2/passwords/validate", new { username = "FormUser1", password = "short" }))).GetProperty("code").GetInt32());
        var r = await c.Post("/_h/auth/v2/signup", new { username = "FormUser1", password = "correct-horse-1", birthday = "2000-01-01T05:00:00.000Z", gender = 1, isTosAgreementBoxChecked = true, inviteKey = await app.CreateInviteAsync() });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("/home?nu=true", (await Client.Json(r)).GetProperty("returnUrl").GetString());
        Assert.Equal(HttpStatusCode.OK, (await c.Get("/v1/users/authenticated")).StatusCode); // signed in by the sign-up
        Assert.Equal(1, (await Client.Json(await app.NewClient().Post("/_h/auth/v1/usernames/validate", new { username = "formuser1" }))).GetProperty("code").GetInt32());

        var l = app.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await l.Post("/_h/auth/v2/login", new { ctype = "Username", cvalue = "FormUser1", password = "correct-horse-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await l.Get("/v1/users/authenticated")).StatusCode);
    }
}
