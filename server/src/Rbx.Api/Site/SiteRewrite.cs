using System.Text.RegularExpressions;

namespace Rbx.Api.Site;





public static partial class SiteRewrite
{
    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)(?:(?<h>[a-z0-9-]+)\.)?roblox\.com(?![a-z0-9.-])", RegexOptions.IgnoreCase)]
    private static partial Regex ApiHost();

    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)(?<h>js|css|static|images)\.rbxcdn\.com", RegexOptions.IgnoreCase)]
    private static partial Regex CdnHost();

    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)(?<h>www-assets|cms-media)\.roblox\.com", RegexOptions.IgnoreCase)]
    private static partial Regex RobloxStaticHost();

    
    [GeneratedRegex(@"(?<q>[""'])https?://(?<h>[a-z0-9-]+)\.\k<q>\.concat\((?<v>[A-Za-z_$][\w$.]*)(?=[,)])", RegexOptions.IgnoreCase)]
    private static partial Regex ConcatHost();

    
    
    [GeneratedRegex(@"(?<q>[""'])https?://(?<h>[a-z0-9-]+)\.\k<q>\+(?<v>\([A-Za-z_$][\w$]*=[A-Za-z_$][\w$.]*\)|[A-Za-z_$][\w$.]*)", RegexOptions.IgnoreCase)]
    private static partial Regex PlusHost();

    
    [GeneratedRegex(@"(?:https?:)?(?<s>\\?/\\?/)apis\.rbxcdn\.com", RegexOptions.IgnoreCase)]
    private static partial Regex ApisCdnHost();

    [GeneratedRegex(@"new URL\((""""\.concat\(this\.baseUrl,""/e\.png""\))\)")]
    private static partial Regex EventStreamUrl();

    [GeneratedRegex(@"(\b(?:eF|em\(eF)|\b[A-Za-z$]{1,3})\(new URL\(e\)\)")]
    private static partial Regex CoreLibNewUrl();

    [GeneratedRegex(@"if\(!(?<a>[A-Za-z$]{1,3})\.some\(function\((?<t>[A-Za-z$]{1,3})\)\{return \k<t>\.startsWith\(""\.""\)\?(?<u>[A-Za-z$]{1,3})\.hostname")]
    private static partial Regex CoreLibAllowlist();

    [GeneratedRegex(@"!(?<f>[A-Za-z$]{1,3})\((?<r>[A-Za-z$]{1,3}),(?<u>[A-Za-z$]{1,3})\.protocol\)\)return (?<y>[A-Za-z$]{1,3})\(\{code:""ForbiddenScheme""")]
    private static partial Regex CoreLibScheme();

    [GeneratedRegex(@"(?<pre>\{key:""withPath"",value:function\((?<e>[A-Za-z$]{1,3})\)\{var (?<n>[A-Za-z$]{1,3})=[A-Za-z$]{1,3}\(this\.url\);return )\k<n>\.pathname=\k<e>,")]
    private static partial Regex CoreLibWithPath();

    // The same core-lib URL helpers in their newer, arrow-function build (www-assets Next pages: gift cards, download).
    /// <summary>Patches that are safe to re-apply (idempotent); the CDN also runs them over bundles cached before they existed.</summary>
    public static string LatePatches(string s)
    {
        s = CoreLibDowncastUrl().Replace(s, "(0,${n}.downcast)(new URL(${r},window.location.href))");
        s = CoreLibAllowlistArrow().Replace(s, "if(${u}.hostname!==window.location.hostname&&!${a}.some(${t}=>${t}.startsWith(\".\")?${u}.hostname");
        return s;
    }

    [GeneratedRegex(@"\(0,(?<n>[A-Za-z$]{1,3})\.downcast\)\(new URL\((?<r>[A-Za-z$]{1,3})\)\)")]
    private static partial Regex CoreLibDowncastUrl();

    [GeneratedRegex(@"if\(!(?<a>[A-Za-z$]{1,3})\.some\((?<t>[A-Za-z$]{1,3})=>\k<t>\.startsWith\(""\.""\)\?(?<u>[A-Za-z$]{1,3})\.hostname")]
    private static partial Regex CoreLibAllowlistArrow();

    [GeneratedRegex(@"(?:https?:)?//[a-z0-9]+\.ingest(?:\.[a-z]+)?\.sentry\.io", RegexOptions.IgnoreCase)]
    private static partial Regex Sentry();

    
    [GeneratedRegex(@"""https://[0-9a-f]{16,}@(?:[a-z0-9]+\.ingest(?:\.[a-z]+)?\.sentry\.io|sentry[a-z0-9.-]*\.(?:rbxinfra|rbx)\.com)/\d+""", RegexOptions.IgnoreCase)]
    private static partial Regex SentryDsn();

    [GeneratedRegex(@"(?:https?:)?//c\.ns1p\.net", RegexOptions.IgnoreCase)]
    private static partial Regex Ns1p();

    
    
    [GeneratedRegex(@"""https://t""\.concat\(\([A-Za-z_$][\w$]*%8\)\.toString\(\),""\.rbxcdn\.com/""\)")]
    private static partial Regex Thumbnails3dHost();

    
    // Typed API clients build "https://<service>.<domain>" at run time; route them through /_h/<service> like the literal hosts.
    [GeneratedRegex(@"""https://""\.concat\(([A-Za-z_$][\w$]*),""\.""\)\.concat\(Roblox\.EnvironmentUrls\.domain\)")]
    private static partial Regex RuntimeServiceHost();

    [GeneratedRegex(@"return""https://create\.""\.concat\([\w$]+\.includes\([\w$]+\)\?""roblox\.com"":[\w$]+,""/""\)")]
    private static partial Regex CreateLink();

    public static string Text(string s)
    {
        // The inbox embeds both official-sender icon variants as SVG data URLs.
        // Keep its existing theme selection and substitute only the icon assets.
        s = s.Replace("data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSI1NiIgaGVpZ2h0PSI1NiIgZmlsbD0ibm9uZSIgdmlld0JveD0iMCAwIDU2IDU2Ij48cGF0aCBmaWxsPSIjMzkzYjNkIiBkPSJNMTEuNjc2IDAgMCA0NC4xNjYgNDMuNTc3IDU2bDExLjY3Ni00NC4xNjZ6bTIwLjQwOSAzNS44MjctMTIuMTc3LTMuMzA4IDMuMjY0LTEyLjM0MiAxMi4xODIgMy4zMDh6Ii8+PC9zdmc+", "/brand/system-mark-black.png");
        s = s.Replace("data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSI1NiIgaGVpZ2h0PSI1NiIgZmlsbD0ibm9uZSIgdmlld0JveD0iMCAwIDU2IDU2Ij48cGF0aCBmaWxsPSIjZmZmIiBkPSJNMTEuNjc2IDAgMCA0NC4xNjYgNDMuNTc3IDU2bDExLjY3Ni00NC4xNjZ6bTIwLjQwOSAzNS44MjctMTIuMTc3LTMuMzA4IDMuMjY0LTEyLjM0MiAxMi4xODIgMy4zMDh6Ii8+PC9zdmc+", "/brand/system-mark-white.png");
        s = s.Replace("I=_>0?\"Plus \".concat(String(_)):\"Roblox Plus\"", "I=_===2000?\"Boost Plus\":\"Ryzon Plus\"");
        s = s.Replace("p=a>0?E6:E5", "p=a===2000?[E5[0],E6[1]]:[E6[1]]");
        s = s.Replace("L=A?p(\"Action.TryItForFree\"):p(\"Action.PricePerMonth\",{price:k,periodType:Sr(a.periodType)})", "L=\"Claim monthly reward\"");
        s = s.Replace("New on Roblox", "New on Ryzon");
        // Brand text in the translation bundles: the footer copyright, the membership name and the redeem page headings.
        s = s.Replace(" Roblox Corporation. Roblox, the Roblox logo and Powering Imagination are among our registered and unregistered trademarks in the U.S. and other countries.",
                      " Ryzon. Not affiliated with, endorsed by or connected to Roblox Corporation.");
        s = s.Replace(" Roblox Corporation. All rights reserved.", " Ryzon. Not affiliated with Roblox Corporation.");
        s = s.Replace("Roblox Plus", "Ryzon Plus");
        s = s.Replace("Redeem Roblox", "Redeem Ryzon").Replace("Roblox Gift Card", "Ryzon Gift Card").Replace("Roblox Card", "Ryzon Card")
             .Replace("Roblox cards", "Ryzon cards").Replace("Roblox Codes", "Ryzon Codes");
        s = CreateLink().Replace(s, "return\"/creator-hub\""); 
        s = RuntimeServiceHost().Replace(s, "\"/_h/\".concat($1)");
        // The orgs client retries 403s with a URL parsed from a (here relative) request URL.
        s = s.Replace("i=new URL(r);return\"POST\"!==n.method&&\"PATCH\"!==n.method", "i=new URL(r,location.href);return\"POST\"!==n.method&&\"PATCH\"!==n.method");
        
        s = s.Replace("\"roblox-player\"", "\"ryzonx-player\"");
        s = Ns1p().Replace(s, "/_h/ns1p"); 
        s = SentryDsn().Replace(s, "\"\""); 
        
        
        s = s.Replace("shouldShowUpsell:!c,isOutOfTrades", "shouldShowUpsell:!1,isOutOfTrades");
        s = Sentry().Replace(s, "/_h/sentry");
        s = ConcatHost().Replace(s, m => $"{m.Groups["q"].Value}{HostPath(m.Groups["h"].Value)}{m.Groups["q"].Value}.concat(\"\"");
        s = PlusHost().Replace(s, m => $"{m.Groups["q"].Value}{HostPath(m.Groups["h"].Value)}{m.Groups["q"].Value}+(({m.Groups["v"].Value}),\"\")");
        
        s = s.Replace("location.protocol+\"//\"+window.location.hostname", "location.protocol+\"//\"+window.location.host");
        s = s.Replace(".concat(window.location.protocol,\"//\").concat(window.location.hostname)", ".concat(window.location.protocol,\"//\").concat(window.location.host)");
        
        s = s.Replace(":\"People You May Know\"", ":\"People You Should Add\"");
        
        
        s = s.Replace("function(e){return e.hasVerifiedBadge}",
            "function(e){return e.hasVerifiedBadge||!0===(window.Roblox&&window.Roblox.CurrentUser&&window.Roblox.CurrentUser.hasVerifiedBadge)}");
        
        s = Thumbnails3dHost().Replace(s, "\"/thumbs/3d/\"");
        
        s = EventStreamUrl().Replace(s, "new URL($1,window.location.href)");
        
        
        s = CoreLibNewUrl().Replace(s, "$1(new URL(e,window.location.href))");
        
        
        s = s.Replace("{key:\"new\",value:function(e,n){return e.port=\"\",new t(e,n)}",
                      "{key:\"new\",value:function(e,n){return e.hostname!==window.location.hostname&&(e.port=\"\"),new t(e,n)}");
        s = CoreLibWithPath().Replace(s, m => $"{m.Groups["pre"].Value}{m.Groups["n"].Value}.pathname=((/^\\/_h\\/[^/]+/.exec({m.Groups["n"].Value}.pathname)||[\"\"])[0])+{m.Groups["e"].Value},");
        s = CoreLibScheme().Replace(s, "!(${u}.protocol===window.location.protocol||${f}(${r},${u}.protocol)))return ${y}({code:\"ForbiddenScheme\"");
        s = LatePatches(s);
        s = CoreLibAllowlist().Replace(s, "if(${u}.hostname!==window.location.hostname&&!${a}.some(function(${t}){return ${t}.startsWith(\".\")?${u}.hostname");
        s = ApisCdnHost().Replace(s, m => Prefix(m, "/_h/apis"));
        s = CdnHost().Replace(s, m => Prefix(m, "/cdn/" + m.Groups["h"].Value.ToLowerInvariant()));
        s = RobloxStaticHost().Replace(s, m => Prefix(m, "/cdn/" + m.Groups["h"].Value.ToLowerInvariant())); 
        
        
        return ApiHost().Replace(s, m =>
        {
            if (!m.Groups["h"].Success || m.Groups["h"].Value.Equals("www", StringComparison.OrdinalIgnoreCase)) return "";
            var h = m.Groups["h"].Value.ToLowerInvariant();
            return ExternalSites.Contains(h) ? m.Value : Prefix(m, "/_h/" + h); 
        });
    }

    
    
    
    
    public static readonly string Stamp = DateTime.UtcNow.ToString("yyMMddHHmmss");
    [GeneratedRegex(@"([""']/cdn/(?:js|css)/[^""'?#]+)(?=[""'])")]
    private static partial Regex CdnReference();

    
    [GeneratedRegex(@"<meta\b[^>]*show-unchecked-badge[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex UncheckedBadge();

    static string NoUncheckedBadge(string html) => UncheckedBadge().Replace(html,
        m => Regex.Replace(m.Value, @"data-show=([""'])True\1", "data-show=$1False$1", RegexOptions.IgnoreCase));

    public static string Html(string s) => NoUncheckedBadge(CdnReference().Replace(Text(s), "$1?v=" + Stamp));

    
    static string HostPath(string host) => host.Equals("www", StringComparison.OrdinalIgnoreCase) ? "" : "/_h/" + host.ToLowerInvariant();

    
    static readonly HashSet<string> ExternalSites = ["blog", "en.help", "help", "corp", "devforum", "about", "careers", "investor"];

    static string Prefix(Match m, string path) => m.Groups["s"].Value.Contains('\\') ? path.Replace("/", "\\/") : path;

    public static bool IsText(string? contentType) =>
        contentType is not null && (contentType.Contains("javascript") || contentType.Contains("css") || contentType.Contains("json") || contentType.Contains("html"));
}
