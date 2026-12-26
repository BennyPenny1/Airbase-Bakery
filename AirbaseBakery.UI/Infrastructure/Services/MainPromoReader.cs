using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

/// <param name="Bakes">The bakes it is limited to, to name them.</param>
public sealed record MainPromo(PromoCode Promo, List<Product> Bakes);

/// <summary>The main promo this request shows. The owner sees a season's promo while previewing that season.</summary>
public sealed class MainPromoReader(StoreDbContext db, StoreCalendar calendar, PickupScheduleService schedule, StorefrontSeasonReader seasons)
{
    private Task<MainPromo?>? promo;

    /// <summary>Null when there is none, or nothing can be ordered with it now. Read once per request.</summary>
    public Task<MainPromo?> GetAsync() => promo ??= ReadAsync();

    private async Task<MainPromo?> ReadAsync()
    {
        string? preview = seasons.Preview?.Key;
        if (await new Promotions(db, calendar).MainAsync(preview) is not { } main || 
            preview is null && !(await schedule.IsTakingOrdersAsync() && await schedule.CanUseAsync(main)))
        {
            return null;
        }

        return new MainPromo(main, main.BakeIds.Count == 0 ? [] : await db.Products.AsNoTracking().Where(p => main.BakeIds.Contains(p.Id)).ToListAsync());
    }
}
