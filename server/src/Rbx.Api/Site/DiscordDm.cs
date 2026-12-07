using System.Text;
using System.Text.Json.Nodes;

namespace Rbx.Api.Site;

/// <summary>
/// Sends a direct message from the Ryzon bot to a Discord user (opens the DM channel, posts one embed). Needs Discord:BotToken (or
/// DISCORD_BOT_TOKEN). Discord:DevLogDms=true writes the message to the API log instead of sending it, for a development machine only.
/// </summary>
public sealed class DiscordDm(IConfiguration cfg, IHttpClientFactory http, ILogger<DiscordDm> log)
{
    public bool Available => cfg.GetValue("Discord:DevLogDms", false) || !string.IsNullOrWhiteSpace(Token);
    string? Token => cfg["Discord:BotToken"] ?? Environment.GetEnvironmentVariable("DISCORD_BOT_TOKEN");

    public async Task<bool> Send(string discordId, string title, string description)
    {
        if (cfg.GetValue("Discord:DevLogDms", false)) { log.LogWarning("DEV DM to {Discord}: {Title} | {Body}", discordId, title, description); return true; }
        if (string.IsNullOrWhiteSpace(Token)) return false;
        try
        {
            var client = http.CreateClient();
            async Task<HttpResponseMessage> Call(string path, JsonObject body)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "https://discord.com/api/v10" + path) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                req.Headers.TryAddWithoutValidation("Authorization", "Bot " + Token);
                return await client.SendAsync(req);
            }
            using var channel = await Call("/users/@me/channels", new JsonObject { ["recipient_id"] = discordId });
            if (!channel.IsSuccessStatusCode) { log.LogWarning("dm: opening the DM channel got {Status}", (int)channel.StatusCode); return false; }
            var id = JsonNode.Parse(await channel.Content.ReadAsStringAsync())?["id"]?.GetValue<string>();
            if (id is null) return false;
            var embed = new JsonObject { ["title"] = title, ["description"] = description, ["color"] = 0x335FFF };
            using var message = await Call($"/channels/{id}/messages", new JsonObject { ["embeds"] = new JsonArray(embed) });
            if (!message.IsSuccessStatusCode) log.LogWarning("dm: sending got {Status}", (int)message.StatusCode);
            return message.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { log.LogWarning("dm: {Error}", e.Message); return false; }
    }
}
