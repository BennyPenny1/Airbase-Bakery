using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AirbaseBakery.Core.Data;

public class SqlServerStoreDbContext(DbContextOptions<SqlServerStoreDbContext> options) : StoreDbContext(options);

public class SqlServerStoreDbContextFactory : IDesignTimeDbContextFactory<SqlServerStoreDbContext>
{
    public SqlServerStoreDbContext CreateDbContext(string[] args)
    {
        DbContextOptions<SqlServerStoreDbContext> options = new DbContextOptionsBuilder<SqlServerStoreDbContext>()
            .UseSqlServer("Server=localhost;Database=AirbaseBakery;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        return new SqlServerStoreDbContext(options);
    }
}