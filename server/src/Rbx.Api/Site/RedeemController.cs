using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

/// <summary>
/// The Redeem page's endpoint (<c>POST /payments-gateway/v1/gift-card/redeem</c>): a code grants Robux and/or a catalog item.
/// Error codes are the page's own (10 already redeemed, 20 invalid code).
/// </summary>
[ApiController]
public class RedeemController(AppDb db) : ControllerBase
{
    public record RedeemRequest(string? PinCode, string? Code);

    public static string Normalize(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    static IActionResult Fail(ControllerBase c, int code) => c.Ok(new { errors = new[] { new { code, message = (string?)null } } });

    [HttpPost("/_h/apis/payments-gateway/v1/gift-card/redeem")]
    [HttpPost("/_h/billing/v1/promocodes/redeem")]
    public async Task<IActionResult> Redeem(RedeemRequest req)
    {
        var me = HttpContext.RequireUser();
        var code = Normalize(req.PinCode ?? req.Code);
        if (code.Length < 4) return Fail(this, 20);
        var rc = await db.RedeemCodes.FirstOrDefaultAsync(x => x.Code == code);
        if (rc is null || (rc.ExpiresAt is { } exp && exp < DateTime.UtcNow)) return Fail(this, 20);
        if (await db.RedeemCodeUses.AnyAsync(u => u.CodeId == rc.Id && u.UserId == me.Id)) return Fail(this, 10);
        if (rc.Uses >= rc.MaxUses) return Fail(this, 10);

        CatalogItem? item = rc.CatalogItemId is { } iid ? await db.CatalogItems.FirstOrDefaultAsync(i => i.Id == iid) : null;
        if (item is not null && rc.Robux == 0 && await db.UserAssets.AnyAsync(a => a.UserId == me.Id && a.CatalogItemId == item.Id)
            && item.Limited == LimitedKind.None && item.TotalQuantity is null) return Fail(this, 10);

        await using var t = await db.Database.BeginTransactionAsync();
        // claim a use atomically so two redeemers cannot both take the last one
        var claimed = await db.RedeemCodes.Where(x => x.Id == rc.Id && x.Uses < x.MaxUses).ExecuteUpdateAsync(s => s.SetProperty(x => x.Uses, x => x.Uses + 1));
        if (claimed == 0) return Fail(this, 10);
        db.RedeemCodeUses.Add(new RedeemCodeUse { CodeId = rc.Id, UserId = me.Id });

        if (rc.Robux > 0)
        {
            await db.Users.Where(u => u.Id == me.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + rc.Robux));
            db.Transactions.Add(new Transaction { UserId = me.Id, Kind = TransactionKind.Adjustment, Description = "Redeemed a code", Amount = rc.Robux });
        }
        if (item is not null)
        {
            var limited = item.Limited != LimitedKind.None || item.TotalQuantity is not null;
            if (limited || !await db.UserAssets.AnyAsync(a => a.UserId == me.Id && a.CatalogItemId == item.Id))
            {
                int? serial = null;
                if (limited && (item.Limited == LimitedKind.LimitedUnique || item.TotalQuantity is not null))
                {
                    serial = (await db.UserAssets.Where(a => a.CatalogItemId == item.Id).MaxAsync(a => a.SerialNumber) ?? 0) + 1;
                    if (item.TotalQuantity is { } total && serial > total) { await t.RollbackAsync(); return Fail(this, 170); }
                }
                db.UserAssets.Add(new UserAsset { UserId = me.Id, CatalogItemId = item.Id, Acquisition = AcquisitionKind.Grant, SerialNumber = serial, Collectible = limited });
            }
        }
        await db.SaveChangesAsync(); await t.CommitAsync();

        return Ok(new
        {
            grantedRobux = rc.Robux, itemName = item?.Name, itemId = item?.Id, itemType = item is null ? null : item.ItemType == ItemType.Bundle ? "Bundle" : "Asset",
            redeemedCredit = 0, redeemedRobux = rc.Robux,
        });
    }
}
