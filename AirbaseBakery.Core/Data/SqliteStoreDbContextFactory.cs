using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AirbaseBakery.Core.Data;

/// <summary>
/// Design-time factory for the SQLite <see cref="StoreDbContext"/>. Without it, EF tooling resolves
/// <see cref="StoreDbContext"/> through <see cref="SqlServerStoreDbContextFactory"/> (a derived type).
/// The EF CLI runs with the startup project (AirbaseBakery.UI) as the working directory.
/// </summary>
public class SqliteStoreDbContextFactory : IDesignTimeDbContextFactory<StoreDbContext>
{
    public StoreDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<StoreDbContext>().UseSqlite("Data Source=airbasebakery.db").Options);
}
