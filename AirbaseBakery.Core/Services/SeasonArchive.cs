using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>Archives seasonal bakes when their season ends and brings them back when it starts.</summary>
public sealed class SeasonArchive(StoreDbContext db, StoreCalendar calendar)
{
    public async Task FollowAsync(CancellationToken cancellationToken = default)
    {
        SeasonCalendar seasons = await calendar.GetSeasonsAsync(cancellationToken);
        foreach (Product bake in await db.Products.ToListAsync(cancellationToken))
        {
            bake.FollowSeason(seasons, calendar.Today);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
