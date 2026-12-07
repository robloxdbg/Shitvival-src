using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using RyzonRCC.World;

namespace RyzonRCC.Protocol;

/// <summary>What the player list shows next to a name, from the website: staff get the admin icon, testers the intern
/// icon, Plus members the Plus glyph after their name, and verified accounts the verified badge.
/// Fetched once per join and kept for the life of the server, so other players' copies of the Player carry it too.</summary>
public static class PlayerFlags
{
    public sealed record Flags(bool Admin, bool Verified, bool Plus, bool Tester)
    {
        /// <summary>Enum.MembershipType stays None: Ryzon Plus is not Roblox Premium, so the player list must not show the
        /// Premium icon. Plus shows as its own glyph after the name instead (see <see cref="DecorateName"/>).</summary>
        public int MembershipType => 0;
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };
    static readonly ConcurrentDictionary<long, Flags> Cache = new();

    public static Flags? Get(long userId) => Cache.GetValueOrDefault(userId);

    public static async Task<Flags?> FetchAsync(long userId)
    {
        if (Cache.TryGetValue(userId, out var known)) return known;
        try
        {
            using var res = await Http.PostAsJsonAsync($"{Appearance.Api}/_h/gamejoin/v1/player-flags", new { players = new[] { userId } });
            if (!res.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            foreach (var p in doc.RootElement.GetProperty("players").EnumerateArray())
            {
                if (p.GetProperty("userId").GetInt64() != userId) continue;
                bool B(string k) => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True;
                var flags = new Flags(B("admin"), B("verified"), B("plus"), B("tester"));
                Cache[userId] = flags;
                return flags;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException)
        {
            Log.Warn($"player flags for {userId}: {e.Message}");
        }
        return null;
    }

    /// <summary>Roblox's private-use glyph for Roblox Plus (U+E003), drawn by the client's font in the player list, chat and
    /// name tags.</summary>
    public const string PlusGlyph = "\uE003";

    /// <summary>The display name everyone sees: Plus members carry the Plus glyph after it.</summary>
    public static string DecorateName(string displayName, Flags? f) =>
        f is { Plus: true } && !displayName.EndsWith(PlusGlyph, StringComparison.Ordinal) ? displayName + " " + PlusGlyph : displayName;

    /// <summary>The PlayerPermissionsModule group keys CoreGui reads from NewPlayerGroupDetails.</summary>
    public static Dictionary<object, object?> GroupDetails(Flags? f) => new()
    {
        ["Admin"] = f?.Admin ?? false,
        ["Intern"] = f is { Tester: true, Admin: false },
        ["Star"] = false,
    };
}
