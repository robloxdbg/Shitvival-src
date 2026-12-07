using System.Net.Http.Json;

namespace RyzonRCC;

/// <summary>The calls this server makes to the Ryzon website.</summary>
public sealed class Website(Options options)
{
    readonly HttpClient _http = new() { BaseAddress = new Uri(options.Api + "/"), Timeout = TimeSpan.FromSeconds(10) };

    /// <summary>Reports who is on this server; the website counts visits from it and stops idle jobs.</summary>
    public async Task HeartbeatAsync(IEnumerable<long> players)
    {
        try
        {
            using var r = await _http.PostAsJsonAsync("_h/gamejoin/v1/job-heartbeat", new { port = options.GamePort, players = players.ToArray() });
        }
        catch (Exception e) { Log.Warn($"heartbeat failed: {e.Message}"); }
    }

    /// <summary>True when the website issued this ticket to this user.</summary>
    public async Task<bool> VerifyTicketAsync(long userId, string ticket)
    {
        try
        {
            using var r = await _http.PostAsJsonAsync("_h/gamejoin/v1/verify-ticket", new { userId, ticket });
            var body = await r.Content.ReadFromJsonAsync<TicketAnswer>();
            return body?.Valid == true;
        }
        catch (Exception e) { Log.Warn($"ticket check failed: {e.Message}"); return false; }
    }

    sealed record TicketAnswer(bool Valid);
}
