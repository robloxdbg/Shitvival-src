using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Tests;

[Collection("db")]
public class StoredAssetTests(TestApp app) : CommerceBase(app)
{
    [Fact]
    public async Task A_player_asking_for_the_mpha_shape_gets_it_when_there_is_one()
    {
        const long both = 987654321001, one = 987654321002;
        var dir = Path.Combine(App.Services.GetRequiredService<CreatorStore>().Root, "assets");
        Directory.CreateDirectory(dir);
        var made = new[] { $"{both}", $"{both}.mpha", $"{one}" }.Select(n => Path.Combine(dir, n)).ToList();
        foreach (var f in made) await File.WriteAllTextAsync(f, Path.GetFileName(f));
        try
        {
            var c = App.NewClient();
            async Task<string> Location(long id, string? mode)
            {
                object item = mode is null ? new { requestId = "0", assetId = id } : new { requestId = "0", assetId = id, assetResolutionMode = mode };
                return (await Client.Json(await c.Post("/_h/assetdelivery/v1/assets/batch", new[] { item })))[0].GetProperty("location").GetString()!;
            }
            Assert.EndsWith($"/uploaded-assets/{both}?form=mpha", await Location(both, "MPHA"));
            Assert.EndsWith($"/uploaded-assets/{both}", await Location(both, null));
            Assert.EndsWith($"/uploaded-assets/{one}", await Location(one, "MPHA"));
            Assert.Equal($"{both}.mpha", await (await c.Get($"/uploaded-assets/{both}?form=mpha")).Content.ReadAsStringAsync());
            Assert.Equal($"{both}", await (await c.Get($"/uploaded-assets/{both}")).Content.ReadAsStringAsync());
        }
        finally { foreach (var f in made) File.Delete(f); }
    }
}
