using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

/// <summary>Who may manage a place: the experience's owner, or for a group's experience its owner and the ranks that can
/// manage members. Decides the "Shut Down" buttons and the asset-permissions check the game page asks.</summary>
public static class PlacePermissions
{
    /// <summary>The experience a place belongs to (its start place or one of its other places), or null.</summary>
    public static async Task<Experience?> ExperienceOf(AppDb db, CreatorStore store, long placeId)
    {
        var universe = store.Shared().SubPlaces.GetValueOrDefault(placeId);
        return await db.Experiences.AsNoTracking().FirstOrDefaultAsync(e => universe == 0 ? e.RootPlaceId == placeId : e.Id == universe);
    }

    public static async Task<bool> CanManage(AppDb db, Experience game, long userId) =>
        game.CreatorType == CreatorType.User
            ? game.CreatorTargetId == userId
            : await db.Groups.AnyAsync(g => g.Id == game.CreatorTargetId && g.OwnerId == userId)
              || await db.GroupMembers.AnyAsync(m => m.GroupId == game.CreatorTargetId && m.UserId == userId && m.Role.CanManageMembers);

    public static async Task<bool> CanManagePlace(AppDb db, CreatorStore store, long placeId, long userId) =>
        await ExperienceOf(db, store, placeId) is { } game && await CanManage(db, game, userId);
}
