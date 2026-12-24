using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

public sealed class SiteCopyReader(StoreDbContext db)
{
    private Task<SiteCopy>? copy;

    public Task<SiteCopy> GetAsync() => copy ??= LoadAsync();

    /// <summary>The tracked row, added on first use; the caller saves the changes.</summary>
    public async Task<SiteCopy> GetForEditAsync(CancellationToken cancellationToken = default)
    {
        SiteCopy? existing = await db.SiteCopy.FindAsync([SiteCopy.SettingsId], cancellationToken);
        return existing ?? db.SiteCopy.Add(new SiteCopy()).Entity;
    }

    private async Task<SiteCopy> LoadAsync() =>
        await db.SiteCopy.AsNoTracking().SingleOrDefaultAsync(c => c.Id == SiteCopy.SettingsId) ?? new SiteCopy();
}
