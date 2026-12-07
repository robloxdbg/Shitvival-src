using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class InboxBundleBadgeTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task New_accounts_get_a_welcome_message_that_can_be_read_and_archived()
    {
        var a = App.NewClient(); var me = await a.SignUp("InboxA");
        Assert.Equal(1, (await Client.Json(await a.Get("/_h/privatemessages/v1/messages/unread/count"))).GetProperty("count").GetInt32());
        var inbox = await Client.Json(await a.Get("/_h/privatemessages/v1/messages?pageSize=20&messageTab=inbox&useCursor=true"));
        var msg = inbox.GetProperty("collection")[0];
        Assert.Equal("Ryzon", msg.GetProperty("sender").GetProperty("name").GetString());
        Assert.Equal(me, msg.GetProperty("recipient").GetProperty("id").GetInt64());
        Assert.True(msg.GetProperty("isSystemMessage").GetBoolean());
        var id = msg.GetProperty("id").GetInt64();

        await a.Post("/_h/privatemessages/v1/messages/mark-read", new { messageIds = new[] { id } });
        Assert.Equal(0, (await Client.Json(await a.Get("/_h/privatemessages/v1/messages/unread/count"))).GetProperty("count").GetInt32());
        var arch = await Client.Json(await a.Post("/_h/privatemessages/v1/messages/archive", new { messageIds = new[] { id, 999999 } }));
        Assert.Equal(999999, arch.GetProperty("failedMessages")[0].GetProperty("messageId").GetInt64()); // not theirs / unknown
        Assert.Equal(0, (await Client.Json(await a.Get("/_h/privatemessages/v1/messages?messageTab=inbox&useCursor=true"))).GetProperty("totalCollectionSize").GetInt32());
        Assert.Equal(1, (await Client.Json(await a.Get("/_h/privatemessages/v1/messages?messageTab=archive&useCursor=true"))).GetProperty("totalCollectionSize").GetInt32());

        // someone else cannot read it
        var b = App.NewClient(); await b.SignUp("InboxB");
        Assert.Equal(HttpStatusCode.BadRequest, (await b.Get($"/_h/privatemessages/v1/messages/{id}")).StatusCode);
    }

    [Fact]
    public async Task Users_message_each_other_within_privacy_and_blocks()
    {
        var a = App.NewClient(); var aid = await a.SignUp("WriterA");
        var b = App.NewClient(); var bid = await b.SignUp("WriterB");
        async Task<bool> Send(Client c, object body) => (await Client.Json(await c.Post("/_h/privatemessages/v1/messages/send", body))).GetProperty("success").GetBoolean();
        async Task<System.Text.Json.JsonElement> Tab(Client c, string tab) => (await Client.Json(await c.Get($"/_h/privatemessages/v1/messages?messageTab={tab}&useCursor=true"))).GetProperty("collection");

        var found = await Client.Json(await a.Post("/_h/users/v1/usernames/users", new { usernames = new[] { "writerb", "NobodyHere" } }));
        Assert.Equal(bid, found.GetProperty("data")[0].GetProperty("id").GetInt64());
        Assert.Equal(1, found.GetProperty("data").GetArrayLength());
        Assert.Contains("New message", await (await a.Get("/my/messages")).Content.ReadAsStringAsync());
        Assert.False(await Send(a, new { recipientId = aid, subject = "me", body = "me" }));
        Assert.False(await Send(a, new { recipientId = bid, subject = "", body = "x" }));
        Assert.True(await Send(a, new { recipientId = bid, subject = "Hi", body = "<b>hello</b>" }));
        var received = (await Tab(b, "inbox"))[0];
        Assert.Equal("WriterA", received.GetProperty("sender").GetProperty("name").GetString());
        Assert.False(received.GetProperty("isSystemMessage").GetBoolean());
        Assert.Equal("&lt;b&gt;hello&lt;/b&gt;", received.GetProperty("body").GetString());
        Assert.Equal("Hi", (await Tab(a, "sent"))[0].GetProperty("subject").GetString());
        Assert.Equal(2, (await Client.Json(await b.Get("/_h/privatemessages/v1/messages/unread/count"))).GetProperty("count").GetInt32()); // with the welcome

        // a reply goes back to the writer, quoting
        Assert.True(await Send(b, new { replyMessageId = received.GetProperty("id").GetInt64(), body = "hey", includePreviousMessage = true }));
        var reply = (await Tab(a, "inbox"))[0];
        Assert.Equal("RE: Hi", reply.GetProperty("subject").GetString());
        Assert.Contains("hello", reply.GetProperty("body").GetString());

        // friends only, then not even them once blocked
        await b.Post("/_h/apis/user-settings-api/v1/user-settings", new { privateMessagePrivacy = "Friends" });
        Assert.False(await Send(a, new { recipientId = bid, subject = "Again", body = "x" }));
        await a.Post($"/v1/users/{bid}/request-friendship"); await b.Post($"/v1/users/{aid}/accept-friend-request");
        Assert.True(await Send(a, new { recipientId = bid, subject = "Friend", body = "x" }));
        Assert.Equal(HttpStatusCode.OK, (await b.Post($"/_h/apis/user-blocking-api/v1/users/{aid}/block-user")).StatusCode);
        Assert.False(await Send(a, new { recipientId = bid, subject = "Blocked", body = "x" }));
        Assert.False((await Client.Json(await a.Get($"/_h/privatemessages/v1/messages/{bid}/can-message"))).GetProperty("canMessage").GetBoolean());
        await App.WithDb(async db => Assert.False(await db.Friendships.AnyAsync()));
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Post($"/v1/users/{bid}/request-friendship")).StatusCode);
        await b.Post($"/_h/apis/user-blocking-api/v1/users/{aid}/unblock-user");
        await b.Post("/_h/apis/user-settings-api/v1/user-settings", new { privateMessagePrivacy = "AllUsers" });
        Assert.True(await Send(a, new { recipientId = bid, subject = "Back", body = "x" }));
    }

    [Fact]
    public async Task Buying_a_bundle_grants_its_parts()
    {
        await App.NewClient().SignUp("SiteAccount"); // user 1, who sells bundles and owns their own copies
        var a = App.NewClient(); var me = await a.SignUp("BundleBuyer"); await Grant(me, 500);
        var hat = await Item("Bundle Hat", 8, 1, null, forSale: false);
        var shirt = await Item("Bundle Shirt", 11, 1, null, forSale: false);
        long bundle = 0;
        await App.WithDb(async db => bundle = (await OperatorCommands.CreateBundleAsync(db, "Test Pack", "d", 1, 120, [hat, shirt])).Id);

        var details = await Client.Json(await a.Get($"/_h/catalog/v1/catalog/items/{bundle}/details?itemType=bundle"));
        Assert.Equal("Bundle", details.GetProperty("itemType").GetString());
        Assert.Equal(2, details.GetProperty("bundledItems").GetArrayLength());
        var shape = await Client.Json(await a.Get($"/_h/catalog/v1/bundles/details?bundleIds[]={bundle}"));
        Assert.Equal("BodyParts", shape[0].GetProperty("bundleType").GetString());

        Assert.Equal(HttpStatusCode.OK, (await a.Post($"/v1/purchases/products/{bundle}", new { expectedPrice = 120 })).StatusCode);
        Assert.Equal(380, await Robux(me));
        await App.WithDb(async db => Assert.Equal(3, await db.UserAssets.CountAsync(x => x.UserId == me && new[] { bundle, hat, shirt }.Contains(x.CatalogItemId))));
        Assert.Equal(HttpStatusCode.OK, (await a.Get($"/bundles/{bundle}/Test-Pack")).StatusCode);
    }

    [Fact]
    public async Task Badges_are_listed_awarded_and_removable()
    {
        var a = App.NewClient(); var me = await a.SignUp("BadgeOwner");
        long universe = 0, badge = 0;
        await App.WithDb(async db =>
        {
            await OperatorCommands.ImportExperiencesAsync(db, [new("Badge Game", "d", "User", me)], RowSource.DevFixture);
            universe = await db.Experiences.Where(e => e.CreatorTargetId == me).Select(e => e.Id).SingleAsync();
            var b = new Badge { UniverseId = universe, Name = "First Steps", Description = "Join the game." }; db.Badges.Add(b); await db.SaveChangesAsync(); badge = b.Id;
            Assert.True(await Site.BadgesController.AwardAsync(db, me, badge));
            Assert.False(await Site.BadgesController.AwardAsync(db, me, badge)); // once
        });
        var list = await Client.Json(await a.Get($"/_h/badges/v1/universes/{universe}/badges"));
        Assert.Equal(1, list.GetProperty("data")[0].GetProperty("statistics").GetProperty("awardedCount").GetInt32());
        Assert.Equal(badge, (await Client.Json(await a.Get($"/_h/badges/v1/users/{me}/badges"))).GetProperty("data")[0].GetProperty("id").GetInt64());

        var html = await (await a.Get($"/badges/{badge}/First-Steps")).Content.ReadAsStringAsync();
        Assert.Contains("Join the game.", html);
        Assert.DoesNotContain("Combat Initiation", html); // the captured page's roblox.com badge is never served
        Assert.DoesNotContain("tr.rbxcdn.com", html);

        Assert.Equal(HttpStatusCode.OK, (await a.Delete($"/_h/badges/v1/user/badges/{badge}")).StatusCode);
        Assert.Equal(0, (await Client.Json(await a.Get($"/_h/badges/v1/users/{me}/badges"))).GetProperty("data").GetArrayLength());
    }
}

[Collection("db")]
public class PlusTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Choosing_Plus_starts_a_free_membership_and_the_site_shows_it()
    {
        var a = App.NewClient(); var me = await a.SignUp("PlusPicker");
        var products = await Client.Json(await a.Get("/_h/apis/subscriptions/v2/products?ProductType=Blackbird&IncludePurchased=false"));
        Assert.Equal("Free", products.GetProperty("products")[0].GetProperty("localizedPriceDisplayString").GetString());

        var r = await a.Get("/upgrades/paymentmethods?ctx=subscription&type=RobloxPlus&id=8043080260230709445");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/plus", r.Headers.Location?.OriginalString);
        Assert.Equal(450, await Robux(me)); // the first month's stipend, nothing charged

        var subs = await Client.Json(await a.Get("/_h/apis/subscriptions/v2/user/subscriptions?ProductType=Blackbird"));
        Assert.Equal(1, subs.GetProperty("subscriptions").GetArrayLength());
        Assert.Equal(0, (await Client.Json(await a.Get("/_h/apis/subscriptions/v2/products?ProductType=Blackbird&IncludePurchased=false"))).GetProperty("products").GetArrayLength());
        var access = await Client.Json(await a.Get("/_h/apis/access-management/v1/upsell-feature-access?featureName=IsRobloxPlusSubscribed"));
        Assert.Equal("Granted", access.GetProperty("access").GetString());

        var html = await (await a.Get("/home")).Content.ReadAsStringAsync();
        Assert.Contains("data-membership=\"blackbird\"", html);
        Assert.DoesNotContain("show-unchecked-badge\" data-show=\"True\"", html); // no age-check chip
    }
}
