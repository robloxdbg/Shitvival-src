using System.Net;
using Rbx.Api.Data;
namespace Rbx.Api.Tests;

[Collection("db")]
public class ThemeTests(TestApp app) : CommerceBase(app)
{
    const string S = "/_h/apis/user-settings-api/v1/user-settings";
    const string Guac = "/_h/apis/guac-v2/v1/bundles/account-settings-ui";

    [Fact]
    public async Task Exclusive_themes_are_for_plus_and_boost_plus_members_only()
    {
        var c = App.NewClient(); var id = await c.SignUp("ThemeUser");
        Assert.Equal("Eligible", (await Client.Json(await c.Get(Guac))).GetProperty("appThemesAccess").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post(S, new { accountTheme = "CosmicDust" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Post(S, new { accountTheme = "NotATheme" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Post(S, new { accountTheme = "Default" })).StatusCode);
        await App.WithDb(async db => { db.PremiumMemberships.Add(new PremiumMembership { UserId = id, Tier = 150, StartedAt = DateTime.UtcNow, CurrentPeriodStart = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddDays(30) }); await db.SaveChangesAsync(); });
        Assert.Equal("Enabled", (await Client.Json(await c.Get(Guac))).GetProperty("appThemesAccess").GetString());
        Assert.Equal(HttpStatusCode.OK, (await c.Post(S, new { accountTheme = "CosmicDust" })).StatusCode);
        Assert.Equal("CosmicDust", (await Client.Json(await c.Get(S))).GetProperty("accountTheme").GetString());
        var page = await (await c.Get("/home")).Content.ReadAsStringAsync();
        Assert.Contains("theme-cosmic-dust", page);
        // a lapsed membership falls back to the default theme
        await App.WithDb(db => Microsoft.EntityFrameworkCore.RelationalQueryableExtensions.ExecuteUpdateAsync(db.PremiumMemberships.Where(p => p.UserId == id), s => s.SetProperty(p => p.ExpiresAt, DateTime.UtcNow.AddDays(-1))));
        Assert.Equal("Default", (await Client.Json(await c.Get(S))).GetProperty("accountTheme").GetString());
        Assert.DoesNotContain("theme-cosmic-dust", await (await c.Get("/home")).Content.ReadAsStringAsync());
    }
}
