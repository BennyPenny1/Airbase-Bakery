using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Tests.Unit;

/// <summary>Turning recipes into amounts to buy and what a roll costs.</summary>
[Category("Unit")]
public class RecipeMathTests
{
    private static ProductIngredient Line(string name, decimal quantity, string unit, int perRolls = 12) =>
        new() { Name = name, Quantity = quantity, Unit = unit, PerRolls = perRolls };

    private static PantryItem Priced(string name, decimal amount, string unit, int cents) =>
        new() { Name = name, PackageAmount = amount, PackageUnit = unit, PackagePriceCents = cents };

    private static Dictionary<string, PantryItem> Pantry(params PantryItem[] items) =>
        items.ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);

    private static Product Bake(string name, params ProductIngredient[] lines) => new() { Name = name, RecipeIngredients = [.. lines] };

    [Test]
    public void KitchenUnitsTurnIntoShopUnits()
    {
        Measures.Convert(15m, "cups", "lbs", "Bread flour")!.Value.Should().BeApproximately(3.968m, 0.001m);
        Measures.Convert(4m, "sticks", "lbs", "Butter")!.Value.Should().BeApproximately(1m, 0.0001m);
        Measures.Convert(6m, "each", "dozen", "Eggs").Should().Be(0.5m);
    }

    [Test]
    public void UnitsThatCantBeComparedGiveNothing()
    {
        Measures.Convert(1m, "cups", "g", "Sprinkles").Should().BeNull("nobody knows what a cup of it weighs");
        Measures.Convert(1m, "packs", "cups", "Yeast").Should().BeNull();
        Measures.Convert(1m, "each", "lbs", "Eggs").Should().BeNull();
    }

    [Test]
    public void ARollCostsItsShareOfEachPackage()
    {
        RecipeCost cost = RecipeCosts.PerRoll(
            [Line("bread flour", 4m, "cups"), Line("Butter", 2m, "sticks"), Line("Warm water", 1m, "cups")],
            Pantry(Priced("Bread Flour", 5m, "lbs", 500), Priced("Butter", 1m, "lbs", 400)));

        cost.MissingPrices.Should().BeEmpty();
        cost.Cents!.Value.Should().BeApproximately(8.82m + 16.67m, 0.02m);
    }

    [Test]
    public void ACostIsUnknownWhileAPriceIsMissing()
    {
        RecipeCost cost = RecipeCosts.PerRoll(
            [Line("Flour", 4m, "cups"), Line("Eggs", 2m, "each"), Line("Sugar", 1m, "cups")],
            Pantry(Priced("Flour", 5m, "lbs", 500), Priced("Eggs", 2m, "lbs", 300)));

        cost.Cents.Should().BeNull();
        cost.MissingPrices.Should().Equal("Eggs", "Sugar");
        RecipeCosts.PerRoll([], Pantry()).Cents.Should().BeNull();
    }

    [TestCase("Water", true)]
    [TestCase("warm water (110 F)", true)]
    [TestCase("Rose water", false)]
    [TestCase("Watermelon", false)]
    public void OnlyTapWaterIsFree(string name, bool free) => RecipeCosts.IsWater(name).Should().Be(free);

    [TestCase("0.1", 1)]
    [TestCase("10", 2)]
    [TestCase("10.00001", 2)]
    [TestCase("10.01", 3)]
    public void WholePackagesAreBought(string needed, int packages) =>
        ShoppingLists.PackagesFor(decimal.Parse(needed, System.Globalization.CultureInfo.InvariantCulture), 5m).Should().Be(packages);

    [Test]
    public void TheSameIngredientAddsUpAcrossUnits()
    {
        ShoppingList list = ShoppingLists.Build(
            [(Bake("Classic", Line("Flour", 4m, "cups"), Line("Yeast", 1m, "packs")), 12), (Bake("Maple", Line("flour", 240m, "g"), Line("Yeast", 2m, "tsp")), 12)],
            Pantry(Priced("Flour", 1m, "lbs", 100)));

        List<GroceryItem> items = list.Groups.SelectMany(x => x.Items).ToList();
        GroceryItem flour = items.Should().ContainSingle(x => x.Name == "Flour").Subject;
        flour.Unit.Should().Be("cups");
        flour.TotalQuantity.Should().BeApproximately(6m, 0.0001m);
        flour.Packages.Should().Be(2, "6 cups weigh 720 g");
        flour.CostCents.Should().Be(200);
        flour.Breakdown.Select(x => x.ProductName).Should().Equal("Classic", "Maple");
        items.Where(x => x.Name == "Yeast").Select(x => x.Unit).Should().BeEquivalentTo("packs", "tsp");
        list.WithoutPrice.Should().Be(2);
    }

    [Test]
    public void WhatIsAtHomeIsNotBought()
    {
        PantryItem flour = Priced("Flour", 5m, "lbs", 500);
        flour.HaveIt = true;

        ShoppingList list = ShoppingLists.Build([(Bake("Classic", Line("Flour", 4m, "cups"), Line("Water", 1m, "cups")), 12)], Pantry(flour));

        list.Count.Should().Be(0);
        list.CostCents.Should().Be(0);
        list.AtHome.Should().ContainSingle().Which.Name.Should().Be("Flour");
    }
}
