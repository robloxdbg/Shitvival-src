using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Site;
namespace Rbx.Api.Tests;

[Collection("db")]
public class EconomyTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Daily_claim_is_atomic_and_retries_do_not_mint_more_currency()
    {
        var c = App.NewClient(); var id = await c.SignUp("DailyUser");
        var before = (await Client.Json(await c.Get("/v1/economy/status"))).GetProperty("balance").GetInt64();
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => c.Post("/v1/economy/daily/claim", new { })));
        Assert.Single(results.Where(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(5, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var status = await Client.Json(await c.Get("/v1/economy/status"));
        Assert.Equal(before + 30, status.GetProperty("balance").GetInt64());
        await App.WithDb(async db => {
            Assert.Equal(1, await db.Transactions.CountAsync(t => t.UserId == id && t.Description.StartsWith("Daily reward")));
            await db.EconomyAccounts.Where(a => a.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.LastDailyClaimAt, DateTime.UtcNow.Date.AddDays(-1)));
        });
        var next = await Client.Json(await c.Post("/v1/economy/daily/claim", new { }));
        Assert.Equal(45, next.GetProperty("amount").GetInt32());
    }

    [Fact]
    public async Task Plus_requires_verified_membership_and_caps_upgrades_at_two_thousand()
    {
        var c = App.NewClient(); var id = await c.SignUp("PlusClaimUser");
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/v1/economy/plus/claim", new { })).StatusCode);
        await App.WithDb(async db => { db.EconomyAccounts.Add(new EconomyAccount { UserId=id, DiscordId="123456789", DiscordMember=true, DiscordVerifiedAt=DateTime.UtcNow }); await db.SaveChangesAsync(); });
        var response = await c.Post("/v1/economy/plus/claim", new { });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var regular = await Client.Json(response);
        Assert.Equal(150, regular.GetProperty("amount").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await c.Post("/v1/economy/plus/claim", new { })).StatusCode);
        await App.WithDb(db => db.EconomyAccounts.Where(a => a.UserId == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.DiscordBooster, true)));
        var upgrade = await Client.Json(await c.Post("/v1/economy/plus/claim", new { }));
        Assert.Equal(1850, upgrade.GetProperty("amount").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await c.Post("/v1/economy/plus/claim", new { })).StatusCode);
        await App.WithDb(async db => Assert.Equal(2000, await db.Transactions.Where(t=>t.UserId==id && t.Kind==TransactionKind.PremiumStipend).SumAsync(t=>t.Amount)));
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Post("/v1/discord/bot/verify", new {discordId="123456789",isMember=true,isBooster=true,observedAt=DateTime.UtcNow})).StatusCode);
    }

    [Fact]
    public async Task Booster_discount_matches_the_item_client_and_the_actual_charge()
    {
        var c=App.NewClient(); var id=await c.SignUp("DiscountBuyer");
        var owner=await App.NewClient().SignUp("DiscountMaker"); var item=await Item("Booster discount hat",8,owner,100);
        await App.WithDb(async db => { db.EconomyAccounts.Add(new EconomyAccount {UserId=id,DiscordId="987654321",DiscordMember=true,DiscordBooster=true,DiscordVerifiedAt=DateTime.UtcNow});await db.SaveChangesAsync(); });
        await c.Post("/v1/economy/plus/claim",new {});
        var details=await Client.Json(await c.Get($"/_h/catalog/v1/catalog/items/{item}/details"));
        Assert.Equal(90,details.GetProperty("price").GetInt64());
        Assert.Equal(10,details.GetProperty("discountInformation").GetProperty("totalDiscountAmount").GetInt64());
        // a discount line the client's own code recognises as Plus
        var line=details.GetProperty("discountInformation").GetProperty("discounts")[0];
        Assert.Equal("BlackbirdSubscription",line.GetProperty("discountCampaign").GetString());
        Assert.Equal("ROBLOX_PLUS",line.GetProperty("discountType").GetString());
        Assert.Equal(100,details.GetProperty("discountInformation").GetProperty("originalPrice").GetInt64());
        var purchased=await c.Post($"/_h/economy/v1/purchases/products/{item}",new {expectedPrice=90});
        Assert.Equal(HttpStatusCode.OK,purchased.StatusCode);
        await App.WithDb(async db => Assert.Equal(1910,await db.Users.Where(u=>u.Id==id).Select(u=>u.Robux).SingleAsync()));
        // A stale or removed boost must never grant the discount merely because the browser shows it.
        await App.WithDb(db=>db.EconomyAccounts.Where(a=>a.UserId==id).ExecuteUpdateAsync(s=>s.SetProperty(a=>a.DiscordVerifiedAt,DateTime.UtcNow.AddMinutes(-6))));
        var expired=await Client.Json(await c.Get($"/_h/catalog/v1/catalog/items/{item}/details"));
        Assert.Equal(100,expired.GetProperty("price").GetInt64());
    }

    [Fact]
    public void Missing_a_day_resets_the_reward_cycle()
    {
        var now = new DateTime(2026,12,1,12,0,0,DateTimeKind.Utc);
        Assert.Equal(1, EconomyController.NextDay(new EconomyAccount { LastDailyClaimAt=now.AddDays(-2), DailyStreak=5 }, now));
        Assert.Equal(1, EconomyController.NextDay(new EconomyAccount { LastDailyClaimAt=now.AddDays(-1), DailyStreak=7 }, now));
    }
}
