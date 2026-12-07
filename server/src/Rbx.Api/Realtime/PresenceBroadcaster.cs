using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Realtime;






public class PresenceBroadcaster(IServiceScopeFactory scopes, PresenceService presence, RealtimePublisher publisher, ILogger<PresenceBroadcaster> log) : BackgroundService
{
    readonly Channel<long> _changed = Channel.CreateUnbounded<long>();

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        presence.Changed += id => _changed.Writer.TryWrite(id);
        return Task.Run(async () =>
        {
            await foreach (var id in _changed.Reader.ReadAllAsync(stoppingToken))
            {
                try { await PublishAsync(id, stoppingToken); }
                catch (Exception e) { log.LogWarning(e, "presence push for {User} failed", id); }
            }
        }, stoppingToken);
    }

    async Task PublishAsync(long userId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        var snapshot = presence.Snapshot(userId, owner?.LastOnlineAt);
        
        if (owner is not null && Privacy.Setting(owner, "whoCanJoinMeInExperiences") == "NoOne")
            snapshot = snapshot with { PlaceId = null, RootPlaceId = null, UniverseId = null, GameId = null, LastLocation = "" };
        var report = new
        {
            userId = snapshot.UserId, userPresenceType = (int)snapshot.Type, lastLocation = snapshot.LastLocation,
            placeId = snapshot.PlaceId, rootPlaceId = snapshot.RootPlaceId, gameId = snapshot.GameId, universeId = snapshot.UniverseId,
            lastOnline = snapshot.LastOnline?.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"), invisibleModeExpiry = (string?)null,
        };
        var friends = await db.Friendships.Where(f => f.UserA == userId).Select(f => f.UserB)
            .Union(db.Friendships.Where(f => f.UserB == userId).Select(f => f.UserA)).ToListAsync(ct);
        friends.Add(userId); 
        
        await publisher.PublishAsync(friends, "PresenceBulkNotifications", _ => new object[]
        {
            new Dictionary<string, object?>
            {
                ["Type"] = "PresenceChanged",
                ["UserId"] = userId,
                ["SessionStarted"] = snapshot.LastOnline is { } l ? new DateTimeOffset(l, TimeSpan.Zero).ToUnixTimeMilliseconds() : 0,
                ["PresenceReport"] = report,
            },
        });
    }
}
