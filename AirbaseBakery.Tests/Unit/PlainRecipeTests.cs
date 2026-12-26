using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Tests.Unit;

public class PlainRecipeTests
{
    [TestCase("1 1/2 cups flour", 1.5, "cups", "flour")]
    [TestCase("1½ cups flour", 1.5, "cups", "flour")]
    [TestCase("½ tsp. salt", 0.5, "tsp", "salt")]
    [TestCase("1-1/2 cups flour", 1.5, "cups", "flour")]
    [TestCase("2-3 tablespoons of honey", 3, "tbsp", "honey")]
    [TestCase("2 to 3 tablespoons honey", 3, "tbsp", "honey")]
    [TestCase("2.5 oz cream cheese", 2.5, "oz", "cream cheese")]
    [TestCase("500g bread flour", 500, "g", "bread flour")]
    [TestCase("1,000 g bread flour", 1000, "g", "bread flour")]
    [TestCase("8 fl oz milk", 8, "fl oz", "milk")]
    [TestCase("- 1 cup butter (2 sticks), softened", 1, "cups", "butter")]
    [TestCase("3 large eggs", 3, "each", "eggs")]
    [TestCase("1. 2 cups sugar", 2, "cups", "sugar")]
    [TestCase("2 tomatoes", 2, "each", "tomatoes")]
    public void ReadsAnIngredient(string line, decimal quantity, string unit, string name)
    {
        RecipeReadLine read = PlainRecipe.Read(line, []).Lines.Should().ContainSingle().Subject;

        (read.Quantity, read.Unit, read.Name).Should().Be((quantity, unit, name));
    }

    [TestCase("Mix until smooth")]
    [TestCase("For the dough:")]
    [TestCase("1. Mix the flour and sugar")]
    [TestCase("30 minutes")]
    [TestCase("350°F oven")]
    [TestCase("1/0 cup sugar")]
    [TestCase("2 bowls are needed because the dough and the filling are mixed apart")]
    [TestCase("")]
    public void SkipsWhatIsNotAnIngredient(string line) => PlainRecipe.Read(line, []).Lines.Should().BeEmpty();

    [TestCase("Pinch of salt", true)]
    [TestCase("Cinnamon to taste", true)]
    [TestCase("1/0 cup sugar", true)]
    [TestCase("1 cup warm water", false)]
    [TestCase("30 minutes", false)]
    [TestCase("For the dough:", false)]
    [TestCase("Mix until smooth", false)]
    public void SaysWhichIngredientsItCouldNotAdd(string line, bool isSaid) =>
        PlainRecipe.Read(line, []).Skipped.Should().HaveCount(isSaid ? 1 : 0);

    [TestCase("Makes 12 rolls", 12)]
    [TestCase("Yield: 10-12", 12)]
    [TestCase("Serves about 8", 8)]
    [TestCase("Makes 2 dozen", 24)]
    [TestCase("12 servings", 12)]
    [TestCase("24 rolls", 24)]
    [TestCase("This makes 24 rolls", 24)]
    [TestCase("Cinnamon rolls", null)]
    public void FindsHowManyItMakes(string line, int? rolls)
    {
        RecipeRead read = PlainRecipe.Read(line + "\n2 cups flour", []);

        read.Rolls.Should().Be(rolls);
        read.Lines.Should().ContainSingle();
    }

    [Test]
    public void UsesThePantrysSpellingAndAisle()
    {
        PantryItem[] known = [new() { Name = "Egg", Category = IngredientCategories.Other }];

        RecipeReadLine read = PlainRecipe.Read("2 eggs", known).Lines.Single();

        (read.Name, read.Category).Should().Be(("Egg", IngredientCategories.Other));
    }

    [TestCase("eggs", IngredientCategories.Dairy)]
    [TestCase("unsalted butter", IngredientCategories.Dairy)]
    [TestCase("ground cinnamon", IngredientCategories.Flavorings)]
    [TestCase("peanut butter", IngredientCategories.Baking)]
    [TestCase("bread flour", IngredientCategories.Baking)]
    public void GuessesTheAisleOfANewIngredient(string name, string category) =>
        PlainRecipe.Read("2 cups " + name, []).Lines.Single().Category.Should().Be(category);
}
