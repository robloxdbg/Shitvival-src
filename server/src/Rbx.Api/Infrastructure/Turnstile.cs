using System.Text.Json;

namespace Rbx.Api.Infrastructure;

public sealed class Turnstile(HttpClient http, IConfiguration config, ILogger<Turnstile> log)
{
    private readonly string? _secret = config["Turnstile:Secret"];

    public bool Enabled => !string.IsNullOrWhiteSpace(_secret);

    public async Task<bool> VerifyAsync(string? token, string? ip)
    {
        if (!Enabled) return true;
        if (string.IsNullOrWhiteSpace(token)) return false;
        var form = new Dictionary<string, string> { ["secret"] = _secret!, ["response"] = token };
        if (!string.IsNullOrWhiteSpace(ip)) form["remoteip"] = ip;
        try
        {
            using var res = await http.PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify", new FormUrlEncodedContent(form));
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return doc.RootElement.TryGetProperty("success", out var ok) && ok.GetBoolean();
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Turnstile verification request failed");
            return false;
        }
    }
}
