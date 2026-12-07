using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Database")]
public class DatabaseInitializationTests
{
    [Test]
    public async Task MigrationsBuildCurrentSchemaAndRecordMigrationHistory()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db =
            new StoreDbContext(new DbContextOptionsBuilder<StoreDbContext>().UseSqlite(connection).Options);

        await db.Database.MigrateAsync();
        db.Products.Add(new Product { Name = "Fresh roll", PriceCents = 425, IsAvailable = true, });
        await db.SaveChangesAsync();

        (await db.Products.SingleAsync()).Name.Should().Be("Fresh roll");
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'";
        Convert.ToInt64(await command.ExecuteScalarAsync()).Should().Be(1L);
        (await db.Database.GetAppliedMigrationsAsync()).Should().NotBeEmpty();
    }

    [Test]
    public async Task FreshSqliteDatabaseIsCreatedOnFirstDevelopmentRun()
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

                await factory.WithDbAsync(async db =>
                {
                    (await db.Products.CountAsync()).Should().Be(0);
                    (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
                });
            }

            File.Exists(path).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}