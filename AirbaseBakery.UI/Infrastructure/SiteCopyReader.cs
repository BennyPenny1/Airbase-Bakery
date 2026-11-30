using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

public sealed class SiteCopyReader(StoreDbContext db)
{
    private Task<SiteCopy>? copy;

    public Task<SiteCopy> GetAsync() => copy ??= LoadAsync();

    private async Task<SiteCopy> LoadAsync() =>
        await db.SiteCopy.AsNoTracking().SingleOrDefaultAsync(c => c.Id == SiteCopy.SettingsId) ?? new SiteCopy();
}
