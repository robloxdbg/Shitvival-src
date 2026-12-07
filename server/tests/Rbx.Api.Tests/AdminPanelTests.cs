using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class AdminPanelTests(TestApp app) : CommerceBase(app)
{
    Client AdminHost() { var c = App.NewClient(); c.Http.BaseAddress = new Uri("http://admin.localhost/"); return c; }

    [Fact]
    public async Task The_panel_only_answers_on_the_admin_host_and_only_to_toolbox_agents()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await App.NewClient().Get("/__admin/api/me")).StatusCode); // not from the main site
        var site = App.NewClient(); var plain = await site.SignUp("PlainUser", "plain-pass-123");
        var agentSite = App.NewClient(); var agent = await agentSite.SignUp("AgentUser", "agent-pass-123");
        await App.WithDb(db => db.Users.Where(u => u.Id == agent).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true)));

        var a = AdminHost();
        Assert.Equal(HttpStatusCode.OK, (await a.Get("/")).StatusCode); // the shell
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.Get("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await a.Post("/api/login", new { username = "PlainUser", password = "plain-pass-123" })).StatusCode); // no access
        Assert.Equal(HttpStatusCode.OK, (await a.Post("/api/login", new { username = "AgentUser", password = "agent-pass-123" })).StatusCode);
        Assert.Equal("AgentUser", (await Client.Json(await a.Get("/api/me"))).GetProperty("name").GetString());
        // a main-site session of a non-agent can't call the panel API
        var p = AdminHost(); await p.Post("/api/login", new { username = "PlainUser", password = "plain-pass-123" });
        Assert.Equal(HttpStatusCode.Unauthorized, (await p.Get("/api/overview")).StatusCode);
    }

    [Fact]
    public async Task Operations_change_data_and_are_audited()
    {
        var agentSite = App.NewClient(); var agent = await agentSite.SignUp("AgentOps", "agent-pass-123");
        var targetSite = App.NewClient(); var target = await targetSite.SignUp("TargetUser");
        await App.WithDb(db => db.Users.Where(u => u.Id == agent).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true)));
        var a = AdminHost(); await a.Post("/api/login", new { username = "AgentOps", password = "agent-pass-123" });

        var grant = await Client.Json(await a.Post("/api/ops/grant-robux", new { userIds = target.ToString(), amount = "500", reason = "Contest prize" }));
        Assert.Equal("success", grant.GetProperty("status").GetString());
        Assert.Equal(500, await Robux(target));
        var overdraw = await Client.Json(await a.Post("/api/ops/grant-robux", new { userIds = target.ToString(), amount = "-9999", reason = "x" }));
        Assert.Equal("error", overdraw.GetProperty("status").GetString());
        Assert.Equal(500, await Robux(target)); // nothing changed

        var launch = await targetSite.Post("/_h/auth/v1/authentication-ticket/");
        Assert.Equal(HttpStatusCode.OK, launch.StatusCode);
        var launchTicket = launch.Headers.GetValues("RBX-Authentication-Ticket").Single();

        var ban = await Client.Json(await a.Post("/api/ops/moderate-user", new { userIds = target.ToString(), kind = "Ban", days = "3", reason = "Harassment" }));
        Assert.Equal("success", ban.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await targetSite.Get("/_h/users/v1/users/authenticated")).StatusCode);
        Assert.Equal("/not-approved", (await targetSite.Get("/home")).Headers.Location?.OriginalString);
        var redeem = await App.NewClient().Post("/_h/auth/v1/authentication-ticket/redeem", new { authenticationTicket = launchTicket });
        Assert.Equal(HttpStatusCode.Forbidden, redeem.StatusCode);
        var notice = await Client.Json(await targetSite.Get("/_h/usermoderation/v1/not-approved"));
        Assert.Equal("Ban 3 Days", notice.GetProperty("punishmentTypeDescription").GetString());
        var self = await Client.Json(await a.Post("/api/ops/moderate-user", new { userIds = agent.ToString(), kind = "Ban", days = "3", reason = "x" }));
        Assert.Equal("error", self.GetProperty("status").GetString());

        await App.WithDb(async db =>
        {
            Assert.True(await db.ModerationActions.AnyAsync(m => m.UserId == target && m.Kind == ModerationKind.Ban && m.EndsAt > DateTime.UtcNow));
            Assert.Equal(2, await db.AdminAudit.CountAsync(x => x.AdminUserId == agent && x.TargetId == target));
            Assert.True(await db.Transactions.AnyAsync(t => t.UserId == target && t.Kind == TransactionKind.Adjustment && t.Amount == 500));
        });
        var hist = await Client.Json(await a.Get("/api/history?op=grant-robux"));
        Assert.Equal(1, hist.GetProperty("data").GetArrayLength());

        var terminate = await Client.Json(await a.Post("/api/ops/moderate-user", new { userIds = target.ToString(), kind = "Terminate", reason = "Repeated violations" }));
        Assert.Equal("success", terminate.GetProperty("status").GetString());
        Assert.Equal("/not-approved", (await targetSite.Get("/home")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, (await targetSite.Get("/not-approved")).StatusCode);
        var permanentNotice = await Client.Json(await targetSite.Get("/_h/usermoderation/v1/not-approved"));
        Assert.Equal("Delete", permanentNotice.GetProperty("punishmentTypeDescription").GetString());
        Assert.False(permanentNotice.GetProperty("canReactivate").GetBoolean());

        var item = await Item("Takedown Hat", 8, target, 10);
        var down = await Client.Json(await a.Post("/api/ops/asset-takedown", new { itemIds = item.ToString(), reason = "IP Violation" }));
        Assert.Equal("success", down.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await App.NewClient().Get($"/_h/catalog/v1/catalog/items/{item}/details")).StatusCode); // gone from the catalog
    }

    [Fact]
    public async Task A_named_redeem_code_can_be_redeemed_by_exactly_its_quantity_of_players_once_each()
    {
        var agentSite = App.NewClient(); var agent = await agentSite.SignUp("AgentCodes", "agent-pass-123");
        await App.WithDb(db => db.Users.Where(u => u.Id == agent).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsAdmin, true)));
        var a = AdminHost(); await a.Post("/api/login", new { username = "AgentCodes", password = "agent-pass-123" });
        var made = await Client.Json(await a.Post("/api/ops/create-redeem-codes", new { type = "robux", robux = "300", quantity = "2", mode = "named", name = "ryzonrobux" }));
        Assert.Equal("success", made.GetProperty("status").GetString());
        var dup = await Client.Json(await a.Post("/api/ops/create-redeem-codes", new { type = "robux", robux = "300", quantity = "2", mode = "named", name = "RYZON-ROBUX" }));
        Assert.Equal("error", dup.GetProperty("status").GetString()); // same name

        var ids = new List<(Client c, long id)>();
        for (var i = 0; i < 3; i++) { var c = App.NewClient(); ids.Add((c, await c.SignUp("Redeemer" + i, "redeem-pass-123"))); }
        const string url = "/_h/apis/payments-gateway/v1/gift-card/redeem";
        var r0 = await Client.Json(await ids[0].c.Post(url, new { pinCode = "ryzon-robux" }));
        Assert.Equal(300, r0.GetProperty("grantedRobux").GetInt64());
        Assert.Equal(10, (await Client.Json(await ids[0].c.Post(url, new { pinCode = "ryzonrobux" }))).GetProperty("errors")[0].GetProperty("code").GetInt32()); // not twice
        Assert.Equal(300, (await Client.Json(await ids[1].c.Post(url, new { pinCode = "RYZONROBUX" }))).GetProperty("grantedRobux").GetInt64());
        Assert.Equal(10, (await Client.Json(await ids[2].c.Post(url, new { pinCode = "ryzonrobux" }))).GetProperty("errors")[0].GetProperty("code").GetInt32()); // used up
        Assert.Equal(20, (await Client.Json(await ids[2].c.Post(url, new { pinCode = "nosuchcode" }))).GetProperty("errors")[0].GetProperty("code").GetInt32());
        Assert.Equal(300, await Robux(ids[0].id)); Assert.Equal(0, await Robux(ids[2].id));

        var rnd = await Client.Json(await a.Post("/api/ops/create-redeem-codes", new { type = "robux", robux = "50", quantity = "1", mode = "random", count = "3" }));
        Assert.Equal(3, rnd.GetProperty("rows").GetArrayLength());
    }
}
