using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Rbx.Api.Infrastructure;

/// <summary>How many people are playing an experience right now: everyone the game servers last reported, across its start
/// place, its other places and its private servers. Read once per request, so a page of game cards costs one lock.</summary>
public static class Occupancy
{
    public static Func<long, long, int> For(HttpContext http)
    {
        var byPlace = http.RequestServices.GetRequiredService<GameJobs>().PlayersByPlace();
        if (byPlace.Count == 0) return (_, _) => 0;
        var subPlaces = new Dictionary<long, long>(http.RequestServices.GetRequiredService<CreatorStore>().Shared().SubPlaces);
        return (universeId, rootPlaceId) =>
            byPlace.Sum(kv => kv.Key == rootPlaceId || subPlaces.GetValueOrDefault(kv.Key) == universeId ? kv.Value : 0);
    }
}