using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Tests.Unit;

public class BakeTicketsTests
{
    private static RecipePart Part(int id, string kind, string name, string ingredient, decimal cups) => new()
    {
        Id = id, Kind = kind, Name = name,
        Lines = [new RecipePartIngredient { Name = ingredient, Quantity = cups, Unit = "cups", PerRolls = 24 }]
    };

    [Test]
    public void BakesThatShareADoughGetOneTicketForAllTheirRolls()
    {
        // Loaded apart, so each bake has its own copy of the dough.
        Product classic = new() { Id = 1, Name = "Classic", Parts = [Part(1, "Dough", "Plain dough", "Flour", 9m), Part(3, "Icing", "Vanilla icing", "Sugar", 4m)] };
        Product maple = new() { Id = 2, Name = "Maple", Parts = [Part(1, "Dough", "Plain dough", "Flour", 9m)] };
        Product cookies = new()
        {
            Id = 3, Name = "Cookies & cream", Parts = [Part(2, "Dough", "Cookie dough", "Flour", 9m)],
            RecipeIngredients = [new ProductIngredient { Name = "Cookies", Quantity = 1m, Unit = "each", PerRolls = 1 }]
        };
        Product plain = new() { Id = 4, Name = "Not ordered", Parts = [Part(9, "Dough", "Rye dough", "Rye", 1m)] };

        IReadOnlyList<BakeTicket> tickets = BakeTickets.Build([(classic, 8), (maple, 30), (cookies, 8), (plain, 0)]);

        tickets.Select(t => (t.Kind, t.Name, t.Rolls)).Should().Equal(
            ("Dough", "Plain dough", 38), ("Dough", "Cookie dough", 8), ("Icing", "Vanilla icing", 8), (null, "Cookies & cream", 8));
        tickets[0].For.Should().Equal(("Maple", 30), ("Classic", 8));
        tickets[0].Lines.Should().Equal(("Flour", 14.25m, "cups"));
        tickets[3].IsWhole.Should().BeFalse();
    }

    [TestCase(11.25, "cups", "11 ¼ cups")]
    [TestCase(1, "cups", "1 cup")]
    [TestCase(0.333, "cups", "⅓ cup")]
    [TestCase(0.1875, "cups", "3 tbsp")]
    [TestCase(2.98, "tbsp", "3 tbsp")]
    [TestCase(3, "each", "3")]
    [TestCase(453.6, "g", "454 g")]
    [TestCase(1.25, "lbs", "1.3 lbs")]
    public void AmountsAreSaidTheWayTheyAreMeasured(decimal amount, string unit, string said) =>
        Measures.ToMeasure(amount, unit).Should().Be(said);
}
