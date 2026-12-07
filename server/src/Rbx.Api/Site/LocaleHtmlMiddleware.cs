using System.Text;

namespace Rbx.Api.Site;

/// <summary>
/// Applies the locale transform to every HTML response. Page controllers build their
/// HTML in several different places, so doing it per-controller kept missing pages.
/// </summary>
public sealed class LocaleHtmlMiddleware(RequestDelegate next)
{
    public const string BundlePatchVersion = "ryzon-chat-members-20261201-4";
    public async Task InvokeAsync(HttpContext ctx, SiteShell shell)
    {
        if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method))
        {
            await next(ctx);
            return;
        }

        var original = ctx.Response.Body;
        await using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try
        {
            await next(ctx);
        }
        finally
        {
            ctx.Response.Body = original;
        }

        var contentType = ctx.Response.ContentType ?? "";
        var isHtml = contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase);
        try
        {
            System.IO.File.AppendAllText(@"C:\Users\Administrator\ryzon\pages\i18n\access.log",
                $"{DateTime.UtcNow:s} {ctx.Request.Path}{ctx.Request.QueryString} {ctx.Response.StatusCode} {contentType} bytes={buffer.Length} html={isHtml}\n");
        }
        catch { }
        if (!isHtml || ctx.Response.StatusCode != 200 || buffer.Length == 0)
        {
            buffer.Position = 0;
            await buffer.CopyToAsync(original);
            return;
        }

        buffer.Position = 0;
        string html;
        using (var reader = new StreamReader(buffer, Encoding.UTF8, true, 4096, leaveOpen: true))
            html = await reader.ReadToEndAsync();

        if (ctx.Request.Path == "/" || ctx.Request.Path == "/login")
        {
            html = System.Text.RegularExpressions.Regex.Replace(html,
                "<div class=\"field\">\\s*<label for=\"inviteKey\">Invite key</label>\\s*<div class=\"input\"><input id=\"inviteKey\"[^>]*></div>\\s*</div>", "");
            html = html.Replace("body.inviteKey = $('inviteKey').value.trim();", "");
            html = html.Replace("if (!body.inviteKey) return (err.textContent = 'Enter your invite key.');", "");
            html = html.Replace(", inviteKey: body.inviteKey }", " }");
            html = html.Replace("</body>", "<link rel=\"stylesheet\" href=\"/brand/discord.css\"><script src=\"/brand/discord.js\" defer></script></body>");
            }



            if (ctx.Request.Path.StartsWithSegments("/upgrades/robux"))
                html = html.Replace("</body>", "<link rel=\"stylesheet\" href=\"/brand/daily.css?v=8\"><script src=\"/brand/daily.js?v=15\" defer></script></body>");
        var code = SiteLocale.Of(ctx);
        var applied = SiteLocale.Apply(html, code, shell.Root);
        try
        {
            System.IO.File.AppendAllText(@"C:\Users\Administrator\ryzon\pages\i18n\access.log",
                $"{DateTime.UtcNow:s}   injected={applied.Contains("locale-switcher-slot")} " +
                $"footer={html.Contains("footer-container")} lang={code} marker={applied.Contains("<!--loc-->")}\n");
        }
        catch { }
        var output = Encoding.UTF8.GetBytes(applied);
        ctx.Response.ContentLength = null;
        await original.WriteAsync(output);
    }
}

