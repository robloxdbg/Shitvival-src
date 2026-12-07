using Microsoft.AspNetCore.Mvc;

namespace Rbx.Api.Site;






[ApiController]
public class ClientSettingsController(IConfiguration config) : ControllerBase
{
    static readonly string[] Applications = ["PCDesktopClient", "PCClientBootstrapper", "MacClientBootstrapper", "PCStudioApp", "SamsungAndroidApp", "GoogleAndroidTVApp"];
    static readonly string[] ClientBinaries = ["WindowsPlayer", "MacPlayer"];
    
    
    static readonly Dictionary<string, string[]> CompressedDictionaries = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PCDesktopClient"] = ["c90a6b9d38912a3dc3a74561177c0fcdab8212ba1951b3256a25a9751efb153f"],
        ["MacDesktopClient"] = ["c90a6b9d38912a3dc3a74561177c0fcdab8212ba1951b3256a25a9751efb153f",
            "3274c4fe58582a02c0acdd9dd5463043c248ff1045b054f59923a70665a8ca79"],
    };
    static readonly string[] MobileBinaries = ["AppAndroidTeleV1.720.1157"];

    [HttpGet("/_h/clientsettings/v2/settings/application/{name}")]
    [HttpGet("/_h/clientsettingscdn/v2/settings/application/{name}")]
    public IActionResult Settings(string name) => SettingsFile(Applications, name);

    
    
    
    [HttpGet("/_h/clientsettings/v2/settings-compressed/application/{name}/{hash}.dcz")]
    [HttpGet("/_h/clientsettingscdn/v2/settings-compressed/application/{name}/{hash}.dcz")]
    public IActionResult CompressedSettings(string name, string hash)
    {
        var app = CompressedDictionaries.Keys.FirstOrDefault(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        var root = config["Pages:Root"];
        if (app is null || string.IsNullOrEmpty(root)) return NotFound();
        var known = CompressedDictionaries[app].FirstOrDefault(h => h.Equals(hash, StringComparison.OrdinalIgnoreCase));
        if (known is null) return NotFound();
        var path = Path.GetFullPath(Path.Combine(root, "client-settings", "compressed", app, known + ".dcz"));
        return System.IO.File.Exists(path) ? PhysicalFile(path, "application/octet-stream") : NotFound();
    }

    [HttpGet("/_h/clientsettings/v2/client-version/{name}")]
    [HttpGet("/_h/clientsettingscdn/v2/client-version/{name}")]
    public IActionResult ClientVersion(string name) => SettingsFile(ClientBinaries, name, "client-version");

    [HttpGet("/_h/clientsettings/v1/mobile-client-version/{name}")]
    [HttpGet("/_h/clientsettingscdn/v1/mobile-client-version/{name}")]
    public IActionResult MobileBinaryVersion(string name) => SettingsFile(MobileBinaries, name, "mobile-client-version");

    
    IActionResult SettingsFile(string[] allowed, string name, string folder = "")
    {
        var known = allowed.FirstOrDefault(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        var root = config["Pages:Root"];
        if (known is null || string.IsNullOrEmpty(root)) return NotFound();
        var path = Path.GetFullPath(Path.Combine(root, "client-settings", folder, known + ".json"));
        return System.IO.File.Exists(path) ? PhysicalFile(path, "application/json") : NotFound();
    }

    
    [HttpGet("/_h/clientsettings/v1/mobile-client-version")]
    [HttpGet("/_h/clientsettingscdn/v1/mobile-client-version")]
    public IActionResult MobileClientVersion() =>
        Content("""{"data":{"UpgradeAction":"None"}}""", "application/json"); 

    
    [HttpGet("/_h/clientsettings/v2/ota-version/{name}")]
    [HttpGet("/_h/clientsettingscdn/v2/ota-version/{name}")]
    public IActionResult OtaVersion(string name) => Ok(Array.Empty<object>());

    [HttpGet("/_h/clientsettings/v2/user-channel")]
    [HttpGet("/_h/clientsettingscdn/v2/user-channel")]
    public IActionResult UserChannel() => Ok(new { channelName = "LIVE" });
}
