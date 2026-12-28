using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

/// <summary>Suggestions to link, merge and rename what is in the recipes.</summary>
[Category("Integration")]
[Category("Owner")]
public class RecipeCleanupTests
{
    private const string Cleanup = "/Owner/RecipeCleanup";

    private static List<T> Lines<T>(params (string Name, decimal Quantity, string Unit, int Makes)[] lines) where T : RecipeLine, new() =>
        lines.Select((l, i) => new T { Name = l.Name, Quantity = l.Quantity, Unit = l.Unit, PerRolls = l.Makes, SortOrder = i }).ToList();

    private static async Task<StoreFactory> WithAsync(List<RecipePart> parts, params (string Name, decimal Quantity, string Unit, int Makes)[] own)
    {
        var factory = new StoreFactory();
        int id = await factory.SeedProductAsync("Maple Bacon", 500);
        await factory.WithDbAsync(async db =>
        {
            Product bake = await db.Products.SingleAsync(p => p.Id == id);
            bake.RecipeIngredients.AddRange(Lines<ProductIngredient>(own));
            bake.CostFromRecipe = true;
            db.RecipeParts.AddRange(parts);
            await db.SaveChangesAsync();
        });
        return factory;
    }

    private static RecipePart Dough(string name, params (string Name, decimal Quantity, string Unit, int Makes)[] lines) =>
        new() { Name = name, Kind = RecipePartKinds.Dough, Lines = Lines<RecipePartIngredient>(lines) };

    private static Task<IReadOnlyList<CleanupSuggestion>> FindAsync(StoreFactory factory) =>
        factory.QueryDbAsync(db => new RecipeCleanup(db, new Pantry(db)).FindAsync());

    private static Task<HttpResponseMessage> PostAsync(HttpClient owner, string handler, string key, bool keepOther = false) =>
        owner.PostFormAsync(Cleanup, new Dictionary<string, string> { ["key"] = key }, $"{Cleanup}?handler={handler}&keepOther={keepOther}");

    [Test]
    public async Task ATypedOutDoughIsLinkedAndTheRestStays()
    {
        // The bake is written for 24, has butter twice, and a bit more flour.
        using StoreFactory factory = await WithAsync(
            [Dough("Plain dough", ("Flour", 4m, "cups", 12), ("Butter", 4m, "tbsp", 12), ("Eggs", 2m, "each", 12), ("Warm water", 1m, "cups", 12))],
            ("Butter", 2m, "cups", 24), ("flour", 9m, "cups", 24), ("Butter", 0.5m, "cups", 24), ("Eggs", 4m, "each", 24), ("Bacon", 1m, "lbs", 24));
        await factory.WithDbAsync(async db =>
        {
            db.PantryItems.AddRange(
                new PantryItem { Name = "Flour", Unit = "cups", PackageAmount = 1, PackageUnit = "cups", PackagePriceCents = 100 },
                new PantryItem { Name = "Butter", Unit = "cups", PackageAmount = 1, PackageUnit = "cups", PackagePriceCents = 100 },
                new PantryItem { Name = "Eggs", Unit = "each", PackageAmount = 1, PackageUnit = "each", PackagePriceCents = 10 },
                new PantryItem { Name = "Bacon", Unit = "lbs", PackageAmount = 1, PackageUnit = "lbs", PackagePriceCents = 240 });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        var link = (await FindAsync(factory)).Should().ContainSingle().Which.Should().BeOfType<LinkSuggestion>().Subject;
        link.Rows.Where(r => r.Differs).Select(r => r.Name).Should().Equal("Flour", "Warm water");
        link.Stays.Should().Equal("Butter", "Bacon");
        (link.CostBefore, link.CostAfter).Should().Be((60, 55), "it takes a little less flour now");
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("See 1 suggestion");
        (await owner.GetStringAsync(Cleanup)).Should().Contain("Maple Bacon has the same dough as your Plain dough").And.Contain("Stays only in this bake");

        (await PostAsync(owner, "Accept", link.Key)).Location().Should().Be(Cleanup);

        Product bake = await factory.QueryDbAsync(db => db.Products.Include(p => p.RecipeIngredients).Include(p => p.Parts).SingleAsync());
        bake.Parts.Should().ContainSingle(p => p.Name == "Plain dough");
        bake.RecipeIngredients.Select(l => (l.Name, l.Quantity)).Should().BeEquivalentTo([("Butter", 2m), ("Bacon", 1m)]);
        bake.UnitCostCents.Should().Be(55);
        (await FindAsync(factory)).Should().BeEmpty();
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("No doubles or mix-ups");
    }

    [Test]
    public async Task OnlyTheSameRecipeIsSuggested()
    {
        using StoreFactory factory = await WithAsync(
            [
                Dough("More butter", ("Flour", 4m, "cups", 12), ("Butter", 8m, "tbsp", 12)),
                Dough("With milk", ("Flour", 4m, "cups", 12), ("Milk", 1m, "cups", 12)),
                Dough("Only flour", ("Flour", 4m, "cups", 12))
            ],
            ("Flour", 4m, "cups", 12), ("Butter", 4m, "tbsp", 12));

        (await FindAsync(factory)).Should().BeEmpty();
    }

    [TestCase(false, "Plain dough")]
    [TestCase(true, "Sweet dough")]
    public async Task DoublesAreMergedIntoTheOneToKeep(bool keepOther, string kept)
    {
        using StoreFactory factory = await WithAsync(
        [
            Dough("Sweet dough", ("Flour", 8m, "cups", 24), ("Eggs", 4m, "each", 24)),
            Dough("Plain dough", ("Flour", 4m, "cups", 12), ("Eggs", 2m, "each", 12))
        ]);
        await factory.WithDbAsync(async db =>
        {
            Product bake = await db.Products.Include(p => p.Parts).SingleAsync();
            bake.PartLinks.Add(new ProductRecipePart { Part = await db.RecipeParts.SingleAsync(p => p.Name == "Plain dough"), Note = "Roll it thinner" });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        var merge = (await FindAsync(factory)).Should().ContainSingle().Which.Should().BeOfType<MergeSuggestion>().Subject;
        merge.Keep.Name.Should().Be("Plain dough", "a bake uses that one");

        await PostAsync(owner, "Accept", merge.Key, keepOther);

        (await factory.QueryDbAsync(db => db.RecipeParts.Select(p => p.Name).ToListAsync())).Should().Equal(kept);
        (await factory.QueryDbAsync(db => db.Products.Include(p => p.Parts).SingleAsync())).Parts.Should().ContainSingle(p => p.Name == kept);
        (await factory.QueryDbAsync(db => db.Set<ProductRecipePart>().SingleAsync())).Note.Should().Be("Roll it thinner", "the bake's own note moves along");
    }

    [Test]
    public async Task MergingKeepsTheStepsAndNotesOfBoth()
    {
        RecipePart first = Dough("Sweet dough", ("Flour", 4m, "cups", 12), ("Eggs", 2m, "each", 12));
        RecipePart second = Dough("Sweet doughs", ("Flour", 4m, "cups", 12), ("Eggs", 2m, "each", 12));
        (first.Notes, second.Steps, second.Notes) = ("Use warm milk", "Knead", "Rise longer");
        using StoreFactory factory = await WithAsync([first, second]);
        CleanupSuggestion merge = (await FindAsync(factory)).OfType<MergeSuggestion>().Single();

        await factory.QueryDbAsync(db => new RecipeCleanup(db, new Pantry(db)).AcceptAsync(merge.Key, false));

        RecipePart kept = await factory.QueryDbAsync(db => db.RecipeParts.SingleAsync());
        kept.Steps.Should().Be("Knead");
        kept.Notes!.Split('\n').Should().BeEquivalentTo("Use warm milk", "Rise longer");
    }

    [TestCase(false, "Eggs")]
    [TestCase(true, "Egg")]
    public async Task OneNameKeepsThePrice(bool keepOther, string kept)
    {
        using StoreFactory factory = await WithAsync(
            [Dough("Plain dough", ("Flour", 4m, "cups", 12), ("Eggs", 2m, "each", 12)), Dough("Milk dough", ("Milk", 4m, "cups", 12), ("eggs", 2m, "each", 12))],
            ("Egg", 1m, "each", 12));
        await factory.WithDbAsync(async db =>
        {
            db.PantryItems.AddRange(
                new PantryItem { Name = "Egg", Unit = "each", PackageAmount = 12, PackageUnit = "each", PackagePriceCents = 480 },
                new PantryItem { Name = "Eggs", Unit = "each" });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        CleanupSuggestion name = (await FindAsync(factory)).Should().ContainSingle().Subject;

        await PostAsync(owner, "Accept", name.Key, keepOther);

        List<string> names = await factory.QueryDbAsync(async db => (await db.Set<RecipePartIngredient>().Select(l => l.Name).ToListAsync())
            .Concat(await db.ProductIngredients.Select(l => l.Name).ToListAsync()).ToList());
        names.Where(n => n.StartsWith("egg", StringComparison.OrdinalIgnoreCase)).Should().HaveCount(3).And.OnlyContain(n => n.Equals(kept, StringComparison.OrdinalIgnoreCase));
        PantryItem item = await factory.QueryDbAsync(db => db.PantryItems.SingleAsync());
        (item.Name, item.PackagePriceCents).Should().Be((kept, 480));
        (await FindAsync(factory)).Should().BeEmpty();
    }

    [Test]
    public async Task WhatIsTurnedDownStaysAwayAndNothingChanges()
    {
        using StoreFactory factory = await WithAsync([Dough("Plain dough", ("Flour", 4m, "cups", 12), ("Eggs", 2m, "each", 12))],
            ("Flour", 4m, "cups", 12), ("Eggs", 2m, "each", 12));
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string key = (await FindAsync(factory)).Single().Key;

        await PostAsync(owner, "Dismiss", key);
        await PostAsync(owner, "Dismiss", key);
        await PostAsync(owner, "Accept", key);

        (await owner.GetStringAsync(Cleanup)).Should().Contain("nothing was done").And.Contain("All tidy");
        (await factory.QueryDbAsync(db => db.ProductIngredients.CountAsync())).Should().Be(2);
        (await factory.QueryDbAsync(db => db.DismissedCleanups.CountAsync())).Should().Be(1);
    }
}
