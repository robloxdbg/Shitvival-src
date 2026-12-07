using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Premium;







public class PremiumService(AppDb db)
{
    public static readonly int[] Tiers = [150, 2000];

    public async Task<bool> IsActiveAsync(long userId, DateTime now) =>
        await db.PremiumMemberships.AnyAsync(p => p.UserId == userId && p.ExpiresAt > now);

    
    public async Task<PremiumMembership> GrantAsync(long userId, int tier, DateTime now, RowSource source = RowSource.User)
    {
        if (!Tiers.Contains(tier)) throw new ArgumentException("Tier must be 150 or 2000.", nameof(tier));
        if (!await db.Users.AnyAsync(u => u.Id == userId)) throw new ArgumentException("Unknown user.", nameof(userId));
        await using var t = await db.Database.BeginTransactionAsync();
        var m = await db.PremiumMemberships.FirstOrDefaultAsync(p => p.UserId == userId);
        if (m is null || m.ExpiresAt <= now)
        {
            if (m is null) { m = new PremiumMembership { UserId = userId }; db.PremiumMemberships.Add(m); }
            m.Tier = tier; m.StartedAt = now; m.CurrentPeriodStart = now; m.ExpiresAt = now.AddMonths(1); m.RenewalEnabled = true; m.Source = source;
            db.Notifications.Add(new Notification { UserId = userId, Category = NotificationCategory.PremiumStarted, Amount = tier });
            await PayStipend(m);
        }
        else { m.Tier = tier; m.RenewalEnabled = true; } 
        await db.SaveChangesAsync();
        await t.CommitAsync();
        return m;
    }

    
    
    
    
    public async Task<int> ProcessRenewalsAsync(DateTime now)
    {
        var processed = 0;
        var due = await db.PremiumMemberships.Where(p => p.ExpiresAt <= now && (p.RenewalEnabled || p.LastStipendPeriodStart != null)).Select(p => p.UserId).ToListAsync();
        foreach (var userId in due)
        {
            await using var t = await db.Database.BeginTransactionAsync();
            
            var m = await db.PremiumMemberships.FromSqlInterpolated($@"SELECT * FROM premium_memberships WHERE ""UserId"" = {userId} FOR UPDATE").SingleAsync();
            if (m.ExpiresAt > now) { await t.RollbackAsync(); continue; }
            if (m.RenewalEnabled)
            {
                while (m.ExpiresAt <= now) { m.CurrentPeriodStart = m.ExpiresAt; m.ExpiresAt = m.ExpiresAt.AddMonths(1); }
                await PayStipend(m);
            }
            else
            {
                m.LastStipendPeriodStart = null; 
                db.Notifications.Add(new Notification { UserId = userId, Category = NotificationCategory.PremiumExpired });
            }
            await db.SaveChangesAsync();
            await t.CommitAsync();
            processed++;
        }
        return processed;
    }

    async Task PayStipend(PremiumMembership m)
    {
        if (m.LastStipendPeriodStart == m.CurrentPeriodStart) return;
        m.LastStipendPeriodStart = m.CurrentPeriodStart;
        await db.Users.Where(u => u.Id == m.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Robux, u => u.Robux + m.Tier));
        db.Transactions.Add(new Transaction { UserId = m.UserId, Kind = TransactionKind.PremiumStipend, Description = $"Premium {m.Tier} stipend", Amount = m.Tier, Source = m.Source });
        db.Notifications.Add(new Notification { UserId = m.UserId, Category = NotificationCategory.PremiumStipend, Amount = m.Tier });
    }
}


public class PremiumRenewalWorker(IServiceScopeFactory scopes, ILogger<PremiumRenewalWorker> log, IConfiguration cfg) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var every = TimeSpan.FromMinutes(cfg.GetValue("Premium:RenewalIntervalMinutes", 15));
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var n = await scope.ServiceProvider.GetRequiredService<PremiumService>().ProcessRenewalsAsync(DateTime.UtcNow);
                if (n > 0) log.LogInformation("Processed {Count} premium renewals", n);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Premium renewal pass failed"); }
            try { await Task.Delay(every, stop); } catch (OperationCanceledException) { }
        }
    }
}
