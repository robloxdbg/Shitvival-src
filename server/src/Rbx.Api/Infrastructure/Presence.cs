using System.Collections.Concurrent;

namespace Rbx.Api.Infrastructure;


public enum PresenceType { Offline = 0, Online = 1, InGame = 2, InStudio = 3, Invisible = 4 }


public sealed record PresenceSnapshot(long UserId, PresenceType Type, long? PlaceId, long? RootPlaceId, long? UniverseId,
    string? GameId, string LastLocation, DateTime? LastOnline, bool Invisible);






public class PresenceService(TimeProvider clock)
{
    
    public static readonly TimeSpan OnlineWindow = TimeSpan.FromSeconds(95);

    sealed record Entry(PresenceType Type, long? PlaceId, long? RootPlaceId, long? UniverseId, string? GameId, string LastLocation, DateTime LastSeen, DateTime Since, bool Invisible);

    readonly ConcurrentDictionary<long, Entry> _live = new();

    
    public event Action<long>? Changed;

    DateTime Now => clock.GetUtcNow().UtcDateTime;

    
    public void Pulse(long userId, string location = "Website")
    {
        var now = Now;
        var e = _live.AddOrUpdate(userId,
            _ => new Entry(PresenceType.Online, null, null, null, null, location, now, now, false),
            (_, old) => old with { Type = old.Type == PresenceType.InGame ? PresenceType.InGame : PresenceType.Online, LastLocation = old.Type == PresenceType.InGame ? old.LastLocation : location, LastSeen = now });
        if (e.Since == now) Changed?.Invoke(userId);
    }

    
    public void SetInGame(long userId, long placeId, long? rootPlaceId, long? universeId, string? gameId, string location)
    {
        var now = Now;
        var before = TypeOf(userId);
        _live[userId] = new Entry(PresenceType.InGame, placeId, rootPlaceId ?? placeId, universeId, gameId, location, now, now, false);
        if (before != PresenceType.InGame) Changed?.Invoke(userId);
    }

    
    public void SetInvisible(long userId, bool invisible)
    {
        var now = Now;
        var before = TypeOf(userId);
        _live.AddOrUpdate(userId,
            _ => new Entry(PresenceType.Online, null, null, null, null, "Website", now, now, invisible),
            (_, old) => old with { Invisible = invisible, LastSeen = now });
        if (before != TypeOf(userId)) Changed?.Invoke(userId);
    }

    public void GoOffline(long userId)
    {
        if (_live.TryRemove(userId, out _)) Changed?.Invoke(userId);
    }

    PresenceType TypeOf(long userId) => _live.TryGetValue(userId, out var e) && e.LastSeen + OnlineWindow > Now ? e.Type : PresenceType.Offline;

    
    
    
    
    public PresenceSnapshot Snapshot(long userId, DateTime? lastOnlineAt)
    {
        var now = Now;
        if (_live.TryGetValue(userId, out var e) && e.LastSeen + OnlineWindow > now)
        {
            if (e.Invisible) return new PresenceSnapshot(userId, PresenceType.Offline, null, null, null, null, "", e.LastSeen, true);
            return new PresenceSnapshot(userId, e.Type, e.PlaceId, e.RootPlaceId, e.UniverseId, e.GameId, e.LastLocation, e.LastSeen, false);
        }
        var online = lastOnlineAt is { } l && l + OnlineWindow > now;
        return new PresenceSnapshot(userId, online ? PresenceType.Online : PresenceType.Offline, null, null, null, null, online ? "Website" : "", lastOnlineAt, false);
    }
}
