using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

/// <summary>Kitchen mode, and the steps and notes it shows.</summary>
[Category("Integration")]
[Category("Owner")]
public class KitchenTests
{
    private const string Kitchen = "/Owner/Kitchen?date=2099-01-01";

    /// <summary>24 rolls ordered, made of a dough and nothing else, and a cake that isn't in the catalog.</summary>
    private static async Task<StoreFactory> WithOrderAsync()
    {
        var factory = new StoreFactory();
        int id = await factory.SeedProductAsync("Classic Roll", 500);
        await factory.WithDbAsync(async db =>
        {
            Product bake = await db.Products.SingleAsync(p => p.Id == id);
            bake.RecipeSteps = "1. Roll it up\n\n2) Bake for 25 minutes";
            db.RecipeParts.Add(new RecipePart
            {
                Name = "Sweet dough", Steps = "Mix", Notes = "Use warm milk", Products = [bake],
                Lines = [new RecipePartIngredient { Name = "Bread flour", Quantity = 4m, Unit = "cups", PerRolls = 12 }]
            });
            db.Orders.Add(new Order
            {
                CustomerId = "cust1", PickupDate = StoreFactory.OpenPickupDate, PaymentStatus = PaymentStatuses.Paid, CreatedAt = DateTimeOffset.UtcNow,
                Items =
                [
                    new OrderItem { ProductId = id, ProductName = "Classic Roll", Quantity = 24, UnitPriceCents = 500 },
                    new OrderItem { ProductName = "Birthday cake", Quantity = 1, UnitPriceCents = 5000 }
                ]
            });
            await db.SaveChangesAsync();
        });
        return factory;
    }

    [Test]
    public async Task ShowsEveryRecipeOfTheDateWithItsAmountsStepsAndNotes()
    {
        using StoreFactory factory = await WithOrderAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync(Kitchen);

        page.Should().Contain("8 cups").And.Contain("Bread flour").And.Contain("Use warm milk").And.Contain("For 24 rolls");
        page.Should().Contain("Put together and bake", "the bake has no ingredients of its own, but still has to be baked");
        page.Should().Contain(">Roll it up</span>").And.Contain(">Bake for 25 minutes</span>", "the typed numbers are left out");
        page.Should().Contain("1 Birthday cake");
        string planner = await owner.GetStringAsync("/Owner/Planner?date=2099-01-01");
        planner.Should().Contain("/Owner/Kitchen?date=2099-01-01").And.Contain("0 of 1 made");
    }

    [Test]
    public async Task OneBakeCanBeMadeInAnyNumber()
    {
        using StoreFactory factory = await WithOrderAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync("/Owner/Kitchen?bake=1")).Should().Contain("For 12 rolls").And.Contain("4 cups");
        (await owner.GetStringAsync("/Owner/Kitchen?bake=1&rolls=30")).Should().Contain("For 30 rolls").And.Contain("10 cups");
        (await owner.GetStringAsync("/Owner/Kitchen?bake=1&rolls=-5")).Should().Contain("For 1 roll");
        (await owner.GetStringAsync("/Owner/Kitchen?bake=1&rolls=99999999999")).Should().Contain("For 12 rolls");
        (await owner.GetAsync("/Owner/Kitchen?bake=99")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.GetAsync("/Owner/Kitchen")).Location().Should().Be("/Owner/Planner");
    }

    [Test]
    public async Task ANoteIsAddedUnderTheOthersAndStaysOnTheRecipe()
    {
        using StoreFactory factory = await WithOrderAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Dictionary<string, string> Note(string text, bool isPart) => new()
        {
            ["Date"] = "2099-01-01", ["At"] = isPart ? "part-1" : "bake-1", ["isPart"] = isPart ? "true" : "false", ["sourceId"] = "1", ["note"] = text
        };

        HttpResponseMessage saved = await owner.PostFormAsync(Kitchen, Note("Rise 10 more minutes", true), "/Owner/Kitchen?handler=Note");
        await owner.PostFormAsync(Kitchen, Note("Needed 5 more minutes", false), "/Owner/Kitchen?handler=Note");
        await owner.PostFormAsync(Kitchen, Note("  ", false), "/Owner/Kitchen?handler=Note");

        saved.Location().Should().Contain("date=2099-01-01").And.Contain("at=part-1");
        (await factory.QueryDbAsync(db => db.RecipeParts.Select(p => p.Notes).SingleAsync())).Should().Be("Use warm milk\nRise 10 more minutes");
        (await factory.QueryDbAsync(db => db.Products.Select(p => p.RecipeNotes).SingleAsync())).Should().Be("Needed 5 more minutes");
        (await owner.GetStringAsync("/Owner/RecipePart/1")).Should().Contain("Rise 10 more minutes");
        (await owner.GetStringAsync("/Owner/BakeRecipe/1")).Should().Contain("Needed 5 more minutes");
        (await factory.CreateBrowser().GetStringAsync("/Catalog")).Should().NotContain("Needed 5 more minutes");
    }

    [Test]
    public async Task StepsAndNotesAreSavedWithTheRecipe()
    {
        using StoreFactory factory = await WithOrderAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.PostFormAsync("/Owner/BakeRecipe/1", new() { ["Input.PartIds"] = "1", ["Text.Steps"] = "Proof\nBake", ["Text.Notes"] = "Turn the pan" });
        await owner.PostFormAsync("/Owner/RecipePart/1", new()
        {
            ["Input.Name"] = "Sweet dough", ["Input.Kind"] = "Dough", ["Input.RecipeMakes"] = "12", ["Text.Steps"] = "Knead", ["Text.Notes"] = ""
        });

        (await owner.PostFormAsync("/Owner/RecipePart/1", new()
        {
            ["Input.Name"] = "Sweet dough", ["Input.Kind"] = "Dough", ["Input.RecipeMakes"] = "12", ["Text.Steps"] = "Knead", ["ReturnUrl"] = "/Owner/Kitchen?bake=1&at=part-1"
        })).Location().Should().Be("/Owner/Kitchen?bake=1&at=part-1", "it goes back to where it was opened");
        (await owner.GetStringAsync("/Owner/RecipePart?copy=1")).Should().Contain("Knead");

        Product bake = await factory.QueryDbAsync(db => db.Products.Include(p => p.Parts).SingleAsync());
        bake.RecipeSteps.Should().Be("Proof\nBake");
        bake.RecipeNotes.Should().Be("Turn the pan");
        bake.Parts.Single().Steps.Should().Be("Knead");
        bake.Parts.Single().Notes.Should().BeNull();
    }

    [Test]
    public async Task ANewLineCountsAsOneCharacterLikeInTheBrowser()
    {
        using StoreFactory factory = await WithOrderAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string steps = string.Join("\r\n", Enumerable.Repeat(new string('a', 99), 40)); // 3,999 as the browser counts it, 4,038 as sent

        await owner.PostFormAsync("/Owner/BakeRecipe/1", new() { ["Input.PartIds"] = "1", ["Text.Steps"] = steps });

        (await factory.QueryDbAsync(db => db.Products.Select(p => p.RecipeSteps).FirstAsync())).Should().HaveLength(3999);
    }
}
