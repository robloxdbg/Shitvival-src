using Microsoft.AspNetCore.Mvc;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;


[ApiController]
[AllowModeratedAccount]
public class BrandController(IConfiguration cfg) : ControllerBase
{
    static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["ReactChat.ryzon.js"] = "application/javascript; charset=utf-8",
        ["GroupDetails.ryzon.js"] = "application/javascript; charset=utf-8",
        ["wordmark.png"] = "image/png", ["classic-wordmark.png"] = "image/png", ["classic-wordmark-alt.png"] = "image/png", ["mark.png"] = "image/png", ["icon.png"] = "image/png", ["favicon.png"] = "image/png",
        ["system-mark-black.png"] = "image/png", ["system-mark-white.png"] = "image/png", ["login-bg.mp4"] = "video/mp4", ["login-bg.jpg"] = "image/jpeg",
        ["economy.js"] = "text/javascript; charset=utf-8", ["create.js"] = "text/javascript; charset=utf-8", ["daily.js"] = "text/javascript; charset=utf-8", ["economy.css"] = "text/css; charset=utf-8", ["discord.svg"] = "image/svg+xml", ["discord.js"] = "text/javascript; charset=utf-8", ["discord.css"] = "text/css; charset=utf-8",
        ["ryzon-icons.woff2"] = "font/woff2", ["ryzon-icons.ttf"] = "font/ttf", ["boost-plus.png"] = "image/png", ["app-icon.png"] = "image/png", ["ryzon-glyphs.woff2"] = "font/woff2", ["ryzon-glyphs.ttf"] = "font/ttf", ["brand.css"] = "text/css; charset=utf-8",
    };

    [HttpGet("/brand/{name}")]
    public IActionResult Get(string name)
    {
        if (!Files.TryGetValue(name, out var type)) return NotFound();
        var path = Path.Combine(AppContext.BaseDirectory, "Site", "brand", name);
        // the login background is large and never changes in place (a new cut gets a ?v=): let browsers keep it and seek in it
        if (name is "login-bg.mp4" or "login-bg.jpg")
        {
            Response.Headers.CacheControl = "public, max-age=604800";
            return PhysicalFile(path, type, enableRangeProcessing: true);
        }
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        if (name is "GroupDetails.ryzon.js" or "ReactChat.ryzon.js") return Content(SiteRewrite.Text(System.IO.File.ReadAllText(path)), type);
        if (name == "brand.css") return Content(System.IO.File.ReadAllText(path) + "\n" + GlyphCss(), type);
        return PhysicalFile(path, type);
    }

    /// <summary>Feature flags for the glyph font (Features:* in appsettings or env, e.g. Features__BoostIcon=false), as the page scripts read them.</summary>
    [HttpGet("/brand/flags.json")]
    public object Flags() => new { boostIcon = BoostIcon, staffBadgeGlyph = StaffBadgeGlyph };

    bool BoostIcon => cfg.GetValue("Features:BoostIcon", true);
    bool StaffBadgeGlyph => cfg.GetValue("Features:StaffBadgeGlyph", true);

    /// <summary>
    /// Rules for ryzon-glyphs (tools/build_glyph_font.py). The staff badge flag swaps the profile header's 24px masked image for the
    /// compact glyph; the boost flag turns on the Boost Plus mark (<c>.rz-boost</c>) wherever the pages place it.
    /// </summary>
    string GlyphCss()
    {
        var css = "@font-face{font-family:'RyzonGlyphs';src:url('/brand/ryzon-glyphs.woff2') format('woff2'),url('/brand/ryzon-glyphs.ttf') format('truetype');font-display:block}\n";
        // Older captured StyleGuide sheets slice the Robux sprite as 16px at 32px; Roblox now ships a 20px sheet.
        css += ".icon-robux-16x16,.icon-robux-gray-16x16,.icon-robux-white-16x16,.icon-robux-gold-16x16,.icon-robux-28x28,.icon-robux{width:20px!important;height:20px!important;background-size:auto auto!important;background-position:0 -20px!important}.icon-robux-28x28{margin:4px!important}"
            + ".light-theme .icon-robux-16x16,.light-theme .icon-robux-gray-16x16,.light-theme .icon-robux-white-16x16,.light-theme .icon-robux-gold-16x16,.light-theme .icon-robux-28x28,.light-theme .icon-robux{background-image:url(https://images.rbxcdn.com/4521c2f80ff092cfe1d678e68b1deaca-economy_small_light.svg)!important}"
            + ".dark-theme .icon-robux-16x16,.dark-theme .icon-robux-gray-16x16,.dark-theme .icon-robux-white-16x16,.dark-theme .icon-robux-gold-16x16,.dark-theme .icon-robux-28x28,.dark-theme .icon-robux{background-image:url(https://images.rbxcdn.com/e3fed0d20e85a51518b2756e66343a5e-economy_small_dark.svg)!important}\n";
        if (BoostIcon)
            css += ".rz-boost{display:inline-block;font-family:'RyzonGlyphs'!important;font-style:normal;font-weight:400;line-height:1;width:1em;height:1em;vertical-align:-.15em}.rz-boost::before{content:'\\e000'}\n";
        if (StaffBadgeGlyph)
            css += ".icon-filled-tilt,.icon-regular-tilt{-webkit-mask:none!important;mask:none!important;background:none!important;--svg:none!important;display:inline-block;width:24px!important;height:24px!important;"
                + "font-family:'RyzonGlyphs'!important;font-size:24px;line-height:24px;text-align:center;color:currentColor}.icon-filled-tilt::before,.icon-regular-tilt::before{content:'\\e001'}\n";
        return css;
    }
}
