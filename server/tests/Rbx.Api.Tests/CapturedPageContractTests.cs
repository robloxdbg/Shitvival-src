using System.Net;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

[Collection("db")]
public class CapturedPageContractTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task Inventory_categories_use_their_own_routes_and_owned_items()
    {
        var viewer = App.NewClient();
        var id = await viewer.SignUp("InventoryViewer");
        var head = await Item("Dynamic head bundle", 17, id, 20);
        var pass = await Item("Test pass", 8, id, 10);
        await App.WithDb(async db =>
        {
            await db.CatalogItems.Where(i => i.Id == head)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.ItemType, ItemType.Bundle).SetProperty(i => i.BundleType, 4));
            await db.CatalogItems.Where(i => i.Id == pass).ExecuteUpdateAsync(s => s.SetProperty(i => i.AssetTypeId, 34));
            db.Experiences.Add(new Experience { Name = "Test place", RootPlaceId = 901, CreatorTargetId = id, CreatorType = CreatorType.User });
            await db.SaveChangesAsync();
        });

        var places = await Client.Json(await viewer.Get($"/_h/inventory/v1/users/{id}/places/inventory?placesTab=Created"));
        Assert.Equal(901, places.GetProperty("data")[0].GetProperty("placeId").GetInt64());
        var heads = await Client.Json(await viewer.Get($"/_h/catalog/v1/users/{id}/bundles/4"));
        Assert.Equal(head, heads.GetProperty("data")[0].GetProperty("id").GetInt64());
        var bundles = await Client.Json(await viewer.Get($"/_h/catalog/v1/users/{id}/bundles"));
        Assert.Equal(head, bundles.GetProperty("data")[0].GetProperty("id").GetInt64());
        var passes = await Client.Json(await viewer.Get($"/_h/apis/game-passes/v1/users/{id}/game-passes"));
        Assert.Equal(pass, passes.GetProperty("gamePasses")[0].GetProperty("gamePassId").GetInt64());
        var privateServers = await Client.Json(await viewer.Get($"/_h/apis/private-servers-api-v2/v2/users/{id}/private-servers"));
        Assert.Empty(privateServers.GetProperty("privateServers").EnumerateArray());
        var other = App.NewClient();
        await other.SignUp("OtherViewer");
        Assert.Equal(HttpStatusCode.Forbidden, (await other.Get($"/_h/apis/private-servers-api-v2/v2/users/{id}/private-servers")).StatusCode);
    }

    [Fact]
    public async Task Catalog_orders_prices_and_returns_creator_badge_and_date()
    {
        var viewer = App.NewClient();
        var id = await viewer.SignUp("VerifiedCreator");
        var cheap = await Item("Sample low", 8, id, 10);
        var expensive = await Item("Sample high", 8, id, 30);
        var created = new DateTime(2020, 9, 1, 12, 0, 0, DateTimeKind.Utc);
        await App.WithDb(async db =>
        {
            await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.HasVerifiedBadge, true));
            await db.CatalogItems.Where(i => i.Id == cheap).ExecuteUpdateAsync(s => s.SetProperty(i => i.CreatedAt, created));
        });

        var search = "/_h/catalog/v2/search/items/details?keyword=Sample&sortType=";
        var asc = await Client.Json(await viewer.Get(search + "4"));
        var desc = await Client.Json(await viewer.Get(search + "PriceDesc"));
        Assert.Equal(cheap, asc.GetProperty("data")[0].GetProperty("id").GetInt64());
        Assert.Equal(expensive, desc.GetProperty("data")[0].GetProperty("id").GetInt64());
        var details = await Client.Json(await viewer.Get($"/_h/catalog/v1/catalog/items/{cheap}/details"));
        Assert.True(details.GetProperty("creatorHasVerifiedBadge").GetBoolean());
        Assert.Equal(created, details.GetProperty("itemCreatedUtc").GetDateTime());
        // The original client hydrates this batch response before rendering its Created row.
        var batch = await Client.Json(await viewer.Post("/_h/catalog/v1/catalog/items/details",
            new { items = new[] { new { id = cheap.ToString(), itemType = "asset" } } }));
        Assert.Equal(created, batch.GetProperty("data")[0].GetProperty("itemCreatedUtc").GetDateTime());

        var page = await viewer.Get($"/catalog/{cheap}/Sample-low");
        var html = await page.Content.ReadAsStringAsync();
        var embedded = System.Text.RegularExpressions.Regex.Match(html, "data-staticcomponentdata=\"([^\"]*)\"");
        Assert.True(embedded.Success);
        // A cache-busting edit previously appended ?v=14 to this JSON and its escaped script tags.
        using var components = System.Text.Json.JsonDocument.Parse(WebUtility.HtmlDecode(embedded.Groups[1].Value));
        var scripts = components.RootElement.GetProperty("ItemDetails")[0].GetProperty("jsBundleTags");
        Assert.All(scripts.EnumerateArray(), script => Assert.StartsWith("<script ", script.GetString()));

    }

    [Fact]
    public async Task Group_profile_only_publishes_reviewed_covers_and_search_uses_site_data()
    {
        var viewer = App.NewClient();
        var id = await viewer.SignUp("CommunityOwner");
        long groupId = 0;
        await App.WithDb(async db =>
        {
            var group = new Group { Name = "Example Community", OwnerId = id, HasVerifiedBadge = true };
            db.Groups.Add(group);
            await db.SaveChangesAsync();
            groupId = group.Id;
            db.GroupImages.Add(new GroupImage
            {
                GroupId = groupId, UploadedByUserId = id, Kind = GroupImageKind.Cover, Status = ReviewStatus.Pending,
                FileName = "11111111111111111111111111111111.png", ContentType = "image/png", Width = 720, Height = 228,
            });
            await db.SaveChangesAsync();
        });

        var request = new { profileId = groupId.ToString(), profileType = "Community" };
        const string route = "/_h/apis/profile-platform-api/v1/profiles/get";
        var pending = await Client.Json(await viewer.Post(route, request, csrf: false));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, pending.GetProperty("components").GetProperty("CoverPhoto").GetProperty("coverPhotoId").ValueKind);
        await App.WithDb(db => db.GroupImages.ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, ReviewStatus.Approved)));
        var profile = await Client.Json(await viewer.Post(route, request, csrf: false));
        var ownerActions = profile.GetProperty("components").GetProperty("Actions");
        Assert.Equal("ViewCommunity", ownerActions.GetProperty("buttons")[0].GetProperty("type").GetString());
        Assert.Contains(ownerActions.GetProperty("contextual").EnumerateArray(), action => action.GetString() == "ConfigureCommunity");
        var visitor = App.NewClient();
        await visitor.SignUp("CommunityVisitor");
        var visitorProfile = await Client.Json(await visitor.Post(route, request));
        Assert.DoesNotContain(visitorProfile.GetProperty("components").GetProperty("Actions").GetProperty("contextual").EnumerateArray(),
            action => action.GetString() == "ConfigureCommunity");
        var cover = profile.GetProperty("components").GetProperty("CoverPhoto").GetProperty("coverPhotoId").GetInt64();
        var thumbnail = await Client.Json(await viewer.Get($"/_h/thumbnails/v1/assets?assetIds={cover}&size=1440x456"));
        Assert.Equal("/group-images/11111111111111111111111111111111.png", thumbnail.GetProperty("data")[0].GetProperty("imageUrl").GetString());

        var settings = $"/_h/groups/v1/groups/{groupId}/settings";
        var settingsPage = await viewer.Get($"/communities/configure?id={groupId}");
        Assert.Equal(HttpStatusCode.OK, settingsPage.StatusCode);
        Assert.Contains("configure-group-web-app", await settingsPage.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.Get($"/communities/configure?id={groupId}")).StatusCode);
        var capturedSettings = await Client.Json(await viewer.Get(settings));
        Assert.True(capturedSettings.TryGetProperty("isApprovalRequired", out _));
        Assert.True(capturedSettings.TryGetProperty("isMemberListVisibleToPublic", out _));
        var edited = await viewer.Send(HttpMethod.Patch, settings, new { isApprovalRequired = true, areGroupFundsVisible = false, slowmode = 30 });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        var saved = await Client.Json(await viewer.Get(settings));
        Assert.True(saved.GetProperty("isApprovalRequired").GetBoolean());
        Assert.False(saved.GetProperty("areGroupFundsVisible").GetBoolean());
        Assert.Equal(30, saved.GetProperty("slowmode").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await visitor.Send(HttpMethod.Patch, settings, new { slowmode = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Send(HttpMethod.Patch, settings, new { slowmode = 1 }, csrf: false)).StatusCode);
        var invalid = await viewer.Send(HttpMethod.Patch, settings, new { areGroupGamesVisible = false, slowmode = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.True((await Client.Json(await viewer.Get(settings))).GetProperty("areGroupGamesVisible").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await viewer.Send(HttpMethod.Patch, $"/_h/groups/v1/groups/{groupId}/description", new { description = "Updated description" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.Send(HttpMethod.Patch, $"/_h/groups/v1/groups/{groupId}/name", new { name = "Updated community" })).StatusCode);
        Assert.Equal("None", (await Client.Json(await viewer.Get(settings))).GetProperty("verificationLevel").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await visitor.Get(settings)).StatusCode);
        var policies = await Client.Json(await viewer.Post("/_h/groups/v1/groups/policies", new { groupIds = new[] { groupId } }, csrf: false));
        Assert.True(policies.GetProperty("groups")[0].GetProperty("canViewGroup").GetBoolean());

        var groups = await Client.Json(await viewer.Get("/_h/groups/v1/groups/search"));
        Assert.Equal(groupId, groups.GetProperty("data")[0].GetProperty("id").GetInt64());
        var players = await Client.Json(await viewer.Get("/_h/apis/search-api/omni-search?verticalType=user&searchQuery=CommunityOwner"));
        Assert.Equal("Scroll", players.GetProperty("paginationMethod").GetString());
        Assert.Equal(id, players.GetProperty("searchResults")[0].GetProperty("contents")[0].GetProperty("contentId").GetInt64());
    }
}
