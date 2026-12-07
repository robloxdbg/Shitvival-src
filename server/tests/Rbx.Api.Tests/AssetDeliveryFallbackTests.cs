using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Rbx.Api.Site;

namespace Rbx.Api.Tests;

public class AssetDeliveryFallbackTests
{
    static readonly byte[] Asset = "version 2.00\nfixture mesh bytes"u8.ToArray();
    static HttpResponseMessage Reply(HttpStatusCode status, byte[]? bytes = null) => new(status) { Content = new ByteArrayContent(bytes ?? []) };

    [Fact]
    public async Task Primary_success_does_not_contact_the_fallback()
    {
        using var h = new Harness(_ => Reply(HttpStatusCode.OK, Asset));
        Assert.Equal(Asset, await h.Fetch.Get(101));
        Assert.Single(h.Requests);
        Assert.Equal("assetdelivery.roblox.com", h.Requests[0].Url.Host);
    }

    [Fact]
    public async Task Primary_refusals_fall_back_without_credentials_and_cache_the_result()
    {
        using var h = new Harness(r => r.RequestUri!.Host == "assetdelivery.roblox.com" ? Reply(HttpStatusCode.Forbidden) : Reply(HttpStatusCode.OK, Asset));
        var originalCookie = File.ReadAllText(h.CookieFile);
        Assert.Equal(Asset, await h.Fetch.Get(102, "7", "a+b/c=", true, "MPHA", "rbx-format/norm_dxt", 987));
        var primary = h.Requests.Where(r => r.Url.Host == "assetdelivery.roblox.com").ToList();
        Assert.Equal(2, primary.Count); Assert.Null(primary[0].Cookie); Assert.NotNull(primary[1].Cookie);
        var fallback = Assert.Single(h.Requests.Where(r => r.Url.Host == "assetdelivery.good3d.xyz"));
        Assert.Null(fallback.Cookie); Assert.Null(fallback.Authorization);
        Assert.Equal("987", fallback.Place); Assert.Equal("rbx-format/norm_dxt", fallback.Accept);
        var query = Uri.UnescapeDataString(fallback.Url.Query);
        Assert.Contains("id=102", query); Assert.Contains("version=7", query); Assert.Contains("contentRepresentationPriorityList=a+b/c=", query);
        Assert.Contains("doNotFallbackToBaselineRepresentation=true", query); Assert.Contains("assetResolutionMode=MPHA", query);
        var calls = h.Requests.Count;
        Assert.Equal(Asset, await h.Fetch.Get(102, "7", "a+b/c=", true, "MPHA", "rbx-format/norm_dxt", 987));
        Assert.Equal(calls, h.Requests.Count); Assert.Equal(originalCookie, File.ReadAllText(h.CookieFile));
    }

    [Fact]
    public async Task Fallback_redirects_do_not_forward_or_refresh_the_Roblox_cookie()
    {
        using var h = new Harness(r =>
        {
            if (r.RequestUri!.Host == "assetdelivery.roblox.com") return Reply(HttpStatusCode.Forbidden);
            if (r.RequestUri.Host == "assetdelivery.good3d.xyz")
            {
                var response = Reply(HttpStatusCode.Redirect);
                response.Headers.Location = new Uri("https://c0.rbxcdn.com/fixture");
                response.Headers.TryAddWithoutValidation("Set-Cookie", ".ROBLOSECURITY=" + new string('x', 80));
                return response;
            }
            return Reply(HttpStatusCode.OK, Asset);
        });
        var cookie = File.ReadAllText(h.CookieFile);
        Assert.Equal(Asset, await h.Fetch.Get(103));
        Assert.All(h.Requests.Where(r => r.Url.Host != "assetdelivery.roblox.com"), r => { Assert.Null(r.Cookie); Assert.Null(r.Authorization); });
        Assert.Equal(cookie, File.ReadAllText(h.CookieFile));
    }

    [Fact]
    public async Task An_unconfigured_session_still_gets_public_fallback_assets()
    {
        using var h = new Harness(r => r.RequestUri!.Host == "assetdelivery.roblox.com" ? Reply(HttpStatusCode.Forbidden) : Reply(HttpStatusCode.OK, Asset), cookie: false);
        Assert.True(h.Fetch.Available); Assert.Equal(Asset, await h.Fetch.Get(104));
        Assert.All(h.Requests, r => Assert.Null(r.Cookie));
    }

    [Fact]
    public async Task A_primary_transport_failure_still_reaches_the_fallback()
    {
        using var h = new Harness(r => r.RequestUri!.Host == "assetdelivery.roblox.com" ? throw new HttpRequestException("test transport failure") : Reply(HttpStatusCode.OK, Asset));
        Assert.Equal(Asset, await h.Fetch.Get(105));
        Assert.Contains(h.Requests, r => r.Url.Host == "assetdelivery.good3d.xyz");
    }

    [Theory]
    [InlineData("<!doctype html><html>challenge</html>")]
    [InlineData("{\"errors\":[{\"message\":\"unavailable\"}]}")]
    public async Task Error_documents_are_never_cached_as_assets(string body)
    {
        using var h = new Harness(r => r.RequestUri!.Host == "assetdelivery.roblox.com" ? Reply(HttpStatusCode.Forbidden) : Reply(HttpStatusCode.OK, System.Text.Encoding.UTF8.GetBytes(body)));
        Assert.Null(await h.Fetch.Get(106));
        Assert.False(File.Exists(h.Fetch.CachePath(106, null, null, null, null, "*/*")));
    }

    [Theory]
    [InlineData("http://c0.rbxcdn.com/fixture")]
    [InlineData("https://example.invalid/fixture")]
    public async Task Fallback_rejects_untrusted_or_insecure_redirects(string location)
    {
        using var h = new Harness(r =>
        {
            if (r.RequestUri!.Host == "assetdelivery.roblox.com") return Reply(HttpStatusCode.Forbidden);
            var response = Reply(HttpStatusCode.Redirect); response.Headers.Location = new Uri(location); return response;
        });
        Assert.Null(await h.Fetch.Get(107));
        Assert.DoesNotContain(h.Requests, r => r.Url.Scheme == "http" || r.Url.Host == "example.invalid");
    }

    [Fact]
    public async Task Cancellation_does_not_start_a_fallback_request()
    {
        using var h = new Harness(_ => Reply(HttpStatusCode.Forbidden));
        using var ct = new CancellationTokenSource(); ct.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.Fetch.Get(108, ct: ct.Token));
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task Fallback_can_be_disabled_without_changing_cookie_authentication()
    {
        using var h = new Harness(_ => Reply(HttpStatusCode.Forbidden), fallback: "");
        Assert.Null(await h.Fetch.Get(109));
        Assert.All(h.Requests, r => Assert.Equal("assetdelivery.roblox.com", r.Url.Host));
    }

    sealed record Seen(Uri Url, string? Cookie, string? Authorization, string? Accept, string? Place);
    sealed class Harness : IDisposable, IHttpClientFactory
    {
        readonly string root = Path.Combine(Path.GetTempPath(), "ryzon-fallback-tests-" + Guid.NewGuid().ToString("N"));
        readonly Handler handler;
        public List<Seen> Requests { get; } = [];
        public string CookieFile { get; }
        public RobloxAssetFetch Fetch { get; }
        public Harness(Func<HttpRequestMessage, HttpResponseMessage> respond, bool cookie = true, string fallback = "https://assetdelivery.good3d.xyz")
        {
            Directory.CreateDirectory(root); CookieFile = Path.Combine(root, "unit-cookie");
            if (cookie) File.WriteAllText(CookieFile, new string('u', 80));
            handler = new Handler(r =>
            {
                string? Header(string name) => r.Headers.TryGetValues(name, out var v) ? string.Join(",", v) : null;
                Requests.Add(new Seen(r.RequestUri!, Header("Cookie"), Header("Authorization"), Header("Accept"), Header("Roblox-Place-Id")));
                return respond(r);
            });
            var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Assets:CacheDir"] = Path.Combine(root, "cache"), ["Assets:CookieFile"] = CookieFile,
                ["Assets:CookieFile2"] = Path.Combine(root, "absent-cookie"), ["Assets:PlaceId"] = "123",
                ["Assets:FallbackBaseUrl"] = fallback,
            }).Build();
            Fetch = new RobloxAssetFetch(cfg, this, NullLogger<RobloxAssetFetch>.Instance);
        }
        public HttpClient CreateClient(string name)
        {
            var client = new HttpClient(handler, disposeHandler: false);
            if (name == "assetdelivery-fallback")
            {
                client.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", "must-not-leave-the-primary");
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "unit-only");
            }
            return client;
        }
        public void Dispose() { handler.Dispose(); Directory.Delete(root, recursive: true); }
    }
    sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(send(request));
    }
}
