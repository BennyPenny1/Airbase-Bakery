using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Database")]
public class DatabaseMigrationTests
{
    [Test]
    public void SqliteMigrationsMatchTheModel()
    {
        using StoreDbContext db = new SqliteStoreDbContextFactory().CreateDbContext([]);
        db.Database.HasPendingModelChanges().Should().BeFalse("add a SQLite migration for every model change");
    }

    [Test]
    public void SqlServerMigrationsMatchTheModel()
    {
        using SqlServerStoreDbContext db = new SqlServerStoreDbContextFactory().CreateDbContext([]);
        db.Database.HasPendingModelChanges().Should().BeFalse("add a SQL Server migration for every model change");
        db.Database.GetMigrations().Should().NotBeEmpty();
    }

    [Test]
    public void ProvidersUseTheirOwnMigrationSets()
    {
        using StoreDbContext sqlite = new SqliteStoreDbContextFactory().CreateDbContext([]);
        using SqlServerStoreDbContext sqlServer = new SqlServerStoreDbContextFactory().CreateDbContext([]);
        sqlite.Database.GetMigrations().Should().NotIntersectWith(sqlServer.Database.GetMigrations());
    }

    [Test]
    public async Task UpgradingAnExistingSqliteDatabasePreservesData()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db =
            new StoreDbContext(new DbContextOptionsBuilder<StoreDbContext>().UseSqlite(connection).Options);
        var migrations = db.Database.GetMigrations().ToList();
        migrations.Should().HaveCountGreaterThan(1);

        await db.GetService<IMigrator>().MigrateAsync(migrations[0]);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Products (Name, Description, PriceCents, IsAvailable) VALUES ('Existing roll', '', 425, 1)");

        await db.Database.MigrateAsync();

        (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        (await db.Products.SingleAsync()).Name.Should().Be("Existing roll");
    }

    [Test]
    public async Task FreshSqliteDatabaseIsMigratedOnFirstDevelopmentRun()
    {
        string directory = Path.Combine(Path.GetTempPath(), "airbase-first-run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "first-run.db");
        try
        {
            await using (var factory = new StoreFactory(databasePath: path))
            {
                using HttpClient client = factory.CreateBrowser();
                using HttpResponseMessage response = await client.GetAsync("/Catalog");
                response.IsSuccessStatusCode.Should().BeTrue();
            }

            File.Exists(path).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}