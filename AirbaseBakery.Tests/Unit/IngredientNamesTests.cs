using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Tests.Unit;

public class IngredientNamesTests
{
    [TestCase("eggs", "Egg")]
    [TestCase(" bread flour", "Bread flour")]
    [TestCase("rye flour", null)]
    public void FindsTheNameTheOwnerAlreadyUses(string name, string? known) =>
        IngredientNames.KnownName(name, ["Egg", "Bread flour"]).Should().Be(known);

    [TestCase("eggs", IngredientCategories.Dairy)]
    [TestCase("unsalted butter", IngredientCategories.Dairy)]
    [TestCase("ground cinnamon", IngredientCategories.Flavorings)]
    [TestCase("peanut butter", IngredientCategories.Baking)]
    [TestCase("bread flour", IngredientCategories.Baking)]
    public void GuessesTheAisleOfANewIngredient(string name, string category) =>
        IngredientNames.GuessCategory(name).Should().Be(category);
}
