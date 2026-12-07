using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rbx.Api.Data;

namespace Rbx.Api.Tests;

/// <summary>Runs the real app against the PostgreSQL test database (ConnectionStrings__Test). Tables are truncated per test.</summary>
public sealed class TestApp : WebApplicationFactory<Program>
{
    public static string ConnectionString =>
        Environment.GetEnvironmentVariable("ConnectionStrings__Test")
        ?? throw new InvalidOperationException("Set ConnectionStrings__Test to a disposable PostgreSQL database.");

    static readonly SemaphoreSlim Gate = new(1, 1);
    static bool _migrated;

    protected override void ConfigureWebHost(IWebHostBuilder b)
    {
        b.UseSetting("ConnectionStrings:Default", ConnectionString);
        b.UseSetting("Groups:CreateCostRobux", "100");
        b.UseSetting("Premium:RenewalWorkerEnabled", "false");
        b.UseSetting("Platform:ConfigFile", Path.Combine(AppContext.BaseDirectory, "platform.test.json"));
        b.UseSetting("Uploads:Dir", Path.Combine(Path.GetTempPath(), "rbx-test-uploads"));
        b.UseSetting("Render:Url", "http://127.0.0.1:9"); // no render service in tests: avatar thumbnails report Error
        // The repo's built page templates (pages/), found by walking up from the test binaries; the CDN cache is never fetched in tests.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "pages", "game"))) dir = dir.Parent;
        if (dir is not null) b.UseSetting("Pages:Root", Path.Combine(dir.FullName, "pages"));
    }

    public async Task ResetAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        if (!_migrated) { await db.Database.MigrateAsync(); _migrated = true; }
        await db.Database.ExecuteSqlRawAsync(
            "TRUNCATE users, sessions, invite_keys, friend_requests, friendships, follows, groups, group_roles, group_members, group_join_requests, group_wall_posts, transactions, moderation_actions, catalog_items, user_assets, notifications, premium_memberships, experiences, experience_votes, experience_plays, conversations, conversation_participants, chat_messages, user_social_links, user_aliases, experience_favorites, experience_follows, item_favorites, group_images, user_avatars, user_worn_items, user_blocks, trades, trade_items, resale_sales, user_outfits, admin_audit, system_messages, bundle_items, badges, user_badges RESTART IDENTITY CASCADE");
    }

    public async Task WithDb(Func<AppDb, Task> f)
    {
        using var scope = Services.CreateScope();
        await f(scope.ServiceProvider.GetRequiredService<AppDb>());
    }

    /// <summary>A browser-like client: keeps cookies and sends the CSRF token it was given.</summary>
    public Client NewClient() => new(CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false }), CreateInviteAsync);

    public async Task<string> CreateInviteAsync()
    {
        var code = Guid.NewGuid().ToString("N");
        await WithDb(async db =>
        {
            db.InviteKeys.Add(new InviteKey { Code = code });
            await db.SaveChangesAsync();
        });
        return code;
    }

    public static Task Serial(Func<Task> f) => Gate.WaitAsync().ContinueWith(async _ => { try { await f(); } finally { Gate.Release(); } }).Unwrap();
}

public sealed class Client(HttpClient http, Func<Task<string>> createInvite)
{
    public HttpClient Http { get; } = http;
    string? _csrf;

    /// <summary>"rbx_session=..." as last set by the server, for clients (like a WebSocket) that need to send it themselves.</summary>
    public string CookieHeader { get; private set; } = "";

    void Capture(HttpResponseMessage r)
    {
        if (r.Headers.TryGetValues("x-csrf-token", out var v)) _csrf = v.First();
        if (r.Headers.TryGetValues("Set-Cookie", out var cookies))
            foreach (var c in cookies.Where(c => c.StartsWith("rbx_session=")))
                CookieHeader = c.Split(';')[0];
    }

    public async Task<HttpResponseMessage> Send(HttpMethod m, string url, object? body = null, bool csrf = true)
    {
        var req = new HttpRequestMessage(m, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (csrf && _csrf is not null) req.Headers.Add("x-csrf-token", _csrf);
        var r = await Http.SendAsync(req);
        Capture(r);
        return r;
    }
    public Task<HttpResponseMessage> Get(string url) => Send(HttpMethod.Get, url);
    public Task<HttpResponseMessage> Post(string url, object? body = null, bool csrf = true) => Send(HttpMethod.Post, url, body ?? new { }, csrf);
    public Task<HttpResponseMessage> Delete(string url) => Send(HttpMethod.Delete, url);
    public async Task<HttpResponseMessage> SendContent(HttpMethod m, string url, HttpContent content)
    {
        var req = new HttpRequestMessage(m, url) { Content = content };
        if (_csrf is not null) req.Headers.Add("x-csrf-token", _csrf);
        var r = await Http.SendAsync(req);
        Capture(r);
        if (r.StatusCode == HttpStatusCode.Forbidden && r.Headers.Contains("x-csrf-token"))
        {   // first call of a session: retry once with the token, as the site's scripts do
            var again = new HttpRequestMessage(m, url) { Content = content };
            again.Headers.Add("x-csrf-token", _csrf!);
            r = await Http.SendAsync(again); Capture(r);
        }
        return r;
    }

    /// <summary>Form-encoded POST, as the legacy jQuery scripts send ($.post with an object).</summary>
    public async Task<HttpResponseMessage> PostForm(string url, Dictionary<string, string> form)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) };
        if (_csrf is not null) req.Headers.Add("x-csrf-token", _csrf);
        var r = await Http.SendAsync(req);
        Capture(r);
        return r;
    }

    public async Task<long> SignUp(string name, string password = "correct-horse-1", string birthday = "2000-01-01")
    {
        var r = await Post("/v1/signup", new { username = name, password, birthday, inviteKey = await createInvite() });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Json(r)).GetProperty("userId").GetInt64();
    }

    public static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
    public static async Task<int> ErrorCode(HttpResponseMessage r) => (await Json(r)).GetProperty("errors")[0].GetProperty("code").GetInt32();
}
