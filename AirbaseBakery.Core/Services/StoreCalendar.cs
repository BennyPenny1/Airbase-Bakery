using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Pickup availability rules: minimum notice (in UK calendar days) and owner-blocked dates.</summary>
public class StoreCalendar(StoreDbContext db, TimeProvider clock)
{
    public const int DefaultNoticeDays = 3;
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), London).DateTime);

    public async Task<int> GetNoticeDaysAsync(CancellationToken cancellationToken = default) =>
        (await db.StoreSettings.AsNoTracking().OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken))?.MinimumNoticeDays ?? DefaultNoticeDays;

    public async Task SetNoticeDaysAsync(int days, CancellationToken cancellationToken = default)
    {
        var settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null) db.StoreSettings.Add(settings = new StoreSettings());
        settings.MinimumNoticeDays = days;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<DateOnly> EarliestPickupAsync(CancellationToken cancellationToken = default) =>
        Today.AddDays(await GetNoticeDaysAsync(cancellationToken));

    public async Task<bool> IsAvailableAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        date >= await EarliestPickupAsync(cancellationToken) && !await db.BlockedDates.AnyAsync(x => x.Date == date, cancellationToken);

    public Task<List<DateOnly>> UpcomingBlockedDatesAsync(CancellationToken cancellationToken = default) =>
        db.BlockedDates.AsNoTracking().Where(x => x.Date >= Today).OrderBy(x => x.Date).Select(x => x.Date).ToListAsync(cancellationToken);
}
