using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Owner")]
public class ShoppingListTests
{
    private const string Planner = "/Owner/Planner?date=2099-01-01";

    /// <summary>A bake with butter of its own and flour from a shared dough, and 24 of them ordered.</summary>
    private static async Task<int> SeedAsync(StoreFactory factory)
    {
        int id = await factory.SeedProductAsync("Classic Roll", 500);
        await factory.WithDbAsync(async db =>
        {
            Product product = await db.Products.SingleAsync(x => x.Id == id);
            product.CostFromRecipe = true;
            product.RecipeIngredients.Add(new ProductIngredient { Name = "Butter", Quantity = 2m, Unit = "sticks", PerRolls = 12, Category = IngredientCategories.Dairy });
            db.RecipeParts.Add(new RecipePart
            {
                Name = "Sweet dough",
                Products = [product],
                Lines = [new RecipePartIngredient { Name = "Bread flour", Quantity = 4m, Unit = "cups", PerRolls = 12 }]
            });
            db.Orders.Add(new Order
            {
                CustomerId = "cust1",
                PickupDate = StoreFactory.OpenPickupDate,
                PaymentStatus = PaymentStatuses.Paid,
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [new OrderItem { ProductId = id, ProductName = "Classic Roll", Quantity = 24, UnitPriceCents = 500 }]
            });
            await db.SaveChangesAsync();
        });
        return id;
    }

    [Test]
    public async Task PlannerCountsSharedPartsAndSaysHowManyPackagesToBuy()
    {
        using var factory = new StoreFactory();
        await SeedAsync(factory);
        await factory.WithDbAsync(async db =>
        {
            db.PantryItems.Add(new PantryItem { Name = "bread flour", PackageAmount = 5m, PackageUnit = "lbs", PackagePriceCents = 499 });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        WebUtility.HtmlDecode(await owner.GetStringAsync(Planner)).Should()
            .Contain("1 × 5 lbs")
            .And.Contain("8 cups needed")
            .And.Contain("4 sticks")
            .And.Contain("About $4.99")
            .And.Contain("1 item without a price");
    }

    [Test]
    public async Task WhatIsAtHomeLeavesTheListUntilItIsPutBack()
    {
        using var factory = new StoreFactory();
        await SeedAsync(factory);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync(Planner)).Should().Contain("Have it: Butter").And.NotContain("Already have");

        using HttpResponseMessage have = await HaveItAsync(owner, true);

        have.StatusCode.Should().Be(HttpStatusCode.Redirect);
        have.Location().Should().Contain("date=2099-01-01");
        (await owner.GetStringAsync(Planner)).Should().Contain("Already have").And.Contain("Put back: Butter").And.NotContain("Have it: Butter");
        (await factory.QueryDbAsync(db => db.PantryItems.SingleAsync())).HaveIt.Should().BeTrue();

        using HttpResponseMessage back = await HaveItAsync(owner, false);

        (await owner.GetStringAsync(Planner)).Should().Contain("Have it: Butter").And.NotContain("Already have");
    }

    private static Task<HttpResponseMessage> HaveItAsync(HttpClient owner, bool haveIt) =>
        owner.PostFormAsync(
            Planner,
            new Dictionary<string, string> { ["name"] = "Butter", ["haveIt"] = haveIt ? "true" : "false", ["date"] = "2099-01-01" },
            "/Owner/Planner?handler=HaveIt");

    [Test]
    public async Task SavingPricesWorksOutWhatABakeCosts()
    {
        using var factory = new StoreFactory();
        int id = await SeedAsync(factory);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("Sweet dough").And.Contain("Used in Classic Roll");

        using HttpResponseMessage saved = await owner.PostFormAsync("/Owner/IngredientPrices", Prices(butterPrice: "4.00"));

        saved.StatusCode.Should().Be(HttpStatusCode.Redirect);
        // 40 g of a 5 lb bag for $5.00 is 8.8 cents, and a sixth of a stick at $4.00 a pound is 16.7.
        (await factory.QueryDbAsync(db => db.Products.SingleAsync(x => x.Id == id))).UnitCostCents.Should().Be(25);
        (await factory.QueryDbAsync(db => db.ProductIngredients.SingleAsync())).Category.Should().Be(IngredientCategories.Other, "its aisle was changed");

        using HttpResponseMessage removed = await owner.PostFormAsync("/Owner/IngredientPrices", Prices(butterPrice: "", butterAmount: ""));

        removed.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.Products.SingleAsync(x => x.Id == id))).UnitCostCents.Should().BeNull();
    }

    [Test]
    public async Task AHalfFilledPriceIsNotSaved()
    {
        using var factory = new StoreFactory();
        await SeedAsync(factory);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage response = await owner.PostFormAsync("/Owner/IngredientPrices", Prices(butterPrice: ""));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Add the price.");
        (await factory.QueryDbAsync(db => db.PantryItems.CountAsync(x => x.PackagePriceCents != null))).Should().Be(0);
    }

    private static Dictionary<string, string> Prices(string butterPrice, string butterAmount = "1") => new()
    {
        ["Prices[0].Name"] = "Bread flour", ["Prices[0].Category"] = IngredientCategories.Baking,
        ["Prices[0].Amount"] = "5", ["Prices[0].Unit"] = "lbs", ["Prices[0].Price"] = "5.00",
        ["Prices[1].Name"] = "Butter", ["Prices[1].Category"] = IngredientCategories.Other,
        ["Prices[1].Amount"] = butterAmount, ["Prices[1].Unit"] = "lbs", ["Prices[1].Price"] = butterPrice
    };
}
