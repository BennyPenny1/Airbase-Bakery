using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AirbaseBakery.Tests;

/// <summary>
/// Migrations for both providers. SQLite is exercised for real. SQL Server has no server in tests, so it is checked
/// for model drift and by generating the SQL its migrations would run.
/// </summary>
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
    }

    [Test]
    public void SqlServerMigrationsGenerateSqlServerSql()
    {
        using SqlServerStoreDbContext db = new SqlServerStoreDbContextFactory().CreateDbContext([]);

        string script = db.GetService<IMigrator>().GenerateScript();

        script.Should().Contain("CREATE TABLE [Products]", "the SQL Server migrations must build the schema");
        script.Should().NotContain("AUTOINCREMENT", "SQLite syntax must not leak into the SQL Server migrations");
    }

    [Test]
    public async Task MigrationsBuildASchemaTheApplicationCanUse()
    {
        await using InMemoryStore store = await InMemoryStore.CreateAsync();

        store.Db.Products.Add(new Product { Name = "Fresh roll", PriceCents = 425, IsAvailable = true, ImagePath = "roll.png", });
        await store.Db.SaveChangesAsync();

        (await store.Db.Products.AsNoTracking().SingleAsync()).Name.Should().Be("Fresh roll");
    }

    // Written against the very first migration, whose schema can never change, so it stays valid as migrations are
    // added. With a single migration it only proves that re-running MigrateAsync is safe; once a second migration
    // exists it becomes a genuine upgrade test.
    [Test]
    public async Task ExistingDatabaseKeepsItsDataWhenMigratedToTheLatestSchema()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db =
            new StoreDbContext(new DbContextOptionsBuilder<StoreDbContext>().UseSqlite(connection).Options);
        string firstMigration = db.Database.GetMigrations().First();
        await db.GetService<IMigrator>().MigrateAsync(firstMigration);
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO Products (Name, Description, PriceCents, MinimumQuantity, IsAvailable, IsFavorite, SeasonKeys)
            VALUES ('Existing roll', '', 425, 1, 1, 0, '[]');
            INSERT INTO CommonQuestions (Id, Question, Answer, SortOrder) VALUES (5, 'Do you ship?', 'No.', 5);
            UPDATE CommonQuestions SET Answer = 'My own words about flavors.' WHERE Id = 1;
            """);

        await db.Database.MigrateAsync();

        (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        Product product = await db.Products.AsNoTracking().SingleAsync();
        product.Name.Should().Be("Existing roll");
        product.PriceCents.Should().Be(425);
        (await db.CommonQuestions.OrderBy(q => q.SortOrder).Select(q => q.Question).ToListAsync()).Should()
            .HaveCount(6).And.HaveElementAt(1, "Can I cancel and get a refund?").And.HaveElementAt(5, "Do you ship?");
        (await db.CommonQuestions.SingleAsync(q => q.Id == 1)).Answer.Should().Be("My own words about flavors.", "the owner wrote it");
        CommonQuestion reworded = await db.CommonQuestions.SingleAsync(q => q.Id == 2);
        (reworded.Question + reworded.Answer).Should().NotContain("flavor").And.NotContain("custom order").And.NotContain("headcount").And.Contain("private pickup request");
        (await db.CommonQuestions.SingleAsync(q => q.Id == 3)).Answer.Should().NotContain("full ingredients", "not every bake lists them");
        (await db.CommonQuestions.SingleAsync(q => q.Question.StartsWith("Can I cancel"))).Answer.Should().Contain("For a private pickup or custom bake, send me a message");
    }

    [Test]
    public async Task FreshSqliteFileIsMigratedOnFirstDevelopmentRun()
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
