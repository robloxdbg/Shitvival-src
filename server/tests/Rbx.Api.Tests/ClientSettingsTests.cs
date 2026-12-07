using System.Net;

namespace Rbx.Api.Tests;

[Collection("db")]
public class ClientSettingsTests(TestApp app) : CommerceBase(app)
{
    [Theory]
    [InlineData("/_h/clientsettings/v2/settings/application/PCDesktopClient", "applicationSettings")]
    [InlineData("/_h/clientsettings/v2/settings/application/PCStudioApp", "applicationSettings")]
    [InlineData("/_h/clientsettingscdn/v2/settings/application/SamsungAndroidApp", "applicationSettings")]
    [InlineData("/_h/clientsettingscdn/v2/settings/application/GoogleAndroidTVApp", "applicationSettings")]
    [InlineData("/_h/clientsettings/v2/client-version/WindowsPlayer", "clientVersionUpload")]
    [InlineData("/_h/clientsettings/v1/mobile-client-version/AppAndroidTeleV1.720.1157", "clientVersionUpload")]
    [InlineData("/_h/clientsettings/v1/mobile-client-version", "UpgradeAction")]
    public async Task Client_startup_files_are_served(string url, string key)
    {
        var r = await App.NewClient().Get(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True((await Client.Json(r)).ToString().Contains(key));
    }

    [Theory]
    [InlineData("PCDesktopClient/c90a6b9d38912a3dc3a74561177c0fcdab8212ba1951b3256a25a9751efb153f")]
    [InlineData("MacDesktopClient/c90a6b9d38912a3dc3a74561177c0fcdab8212ba1951b3256a25a9751efb153f")]
    [InlineData("MacDesktopClient/3274c4fe58582a02c0acdd9dd5463043c248ff1045b054f59923a70665a8ca79")]
    public async Task Desktop_players_get_their_compressed_settings(string file)
    {
        var r = await App.NewClient().Get($"/_h/clientsettingscdn/v2/settings-compressed/application/{file}.dcz");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(new byte[] { 0x28, 0xb5, 0x2f, 0xfd }, (await r.Content.ReadAsByteArrayAsync())[..4]); // zstd
    }

    [Theory]
    [InlineData("/_h/clientsettings/v2/settings/application/Unknown")]
    [InlineData("/_h/clientsettings/v2/client-version/..%2FPCDesktopClient")]
    [InlineData("/_h/clientsettings/v1/mobile-client-version/WindowsPlayer")]
    public async Task Unlisted_names_are_not_found(string url) =>
        Assert.Equal(HttpStatusCode.NotFound, (await App.NewClient().Get(url)).StatusCode);
}
