using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

/// <summary>Recipes on a bake's page, parts that bakes share, and the cost worked out from both.</summary>
[Category("Integration")]
[Category("Owner")]
public class RecipeEditorTests
{
    private const string Part = "/Owner/RecipePart";

    private static Dictionary<string, string> Bake(int id, params (string Name, string Quantity, string Unit)[] rows)
    {
        var fields = new Dictionary<string, string>
        {
            ["Input.Id"] = id.ToString(), ["Input.Name"] = "Classic", ["Input.Price"] = "5.00",
            ["Input.MinimumQuantity"] = "1", ["Input.IsAvailable"] = "true"
        };
        AddRows(fields, rows);
        return fields;
    }

    private static void AddRows(Dictionary<string, string> fields, params (string Name, string Quantity, string Unit)[] rows)
    {
        for (int i = 0; i < rows.Length; i++)
        {
            fields[$"Input.RecipeIngredients[{i}].Name"] = rows[i].Name;
            fields[$"Input.RecipeIngredients[{i}].Quantity"] = rows[i].Quantity;
            fields[$"Input.RecipeIngredients[{i}].Unit"] = rows[i].Unit;
            fields[$"Input.RecipeIngredients[{i}].Category"] = IngredientCategories.Baking;
        }
    }

    private static Task SeedPricesAsync(StoreFactory factory) => factory.WithDbAsync(async db =>
    {
        db.PantryItems.AddRange(
            new PantryItem { Name = "Sugar", Unit = "oz", PackageAmount = 16, PackageUnit = "oz", PackagePriceCents = 320 },
            new PantryItem { Name = "Eggs", Unit = "each", PackageAmount = 12, PackageUnit = "each", PackagePriceCents = 480 });
        await db.SaveChangesAsync();
    });

    private static Task<Product> BakeAsync(StoreFactory factory) => factory.QueryDbAsync(db =>
        db.Products.AsNoTracking().Include(p => p.RecipeIngredients).Include(p => p.Parts).SingleAsync());

    [Test]
    public async Task ARecipeIsSavedForTheRollsItMakes()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Classic", 500);
        string editor = $"/Owner/ProductEdit/{id}";
        Dictionary<string, string> fields = Bake(id, ("Sugar", "2", "Tablespoons"), ("", "", "cups"));
        fields["Input.RecipeMakes"] = "24";

        using HttpResponseMessage saved = await owner.PostFormAsync(editor, fields);

        saved.Location().Should().Be("/Owner/Products");
        ProductIngredient line = (await BakeAsync(factory)).RecipeIngredients.Should().ContainSingle().Subject;
        (line.Name, line.Quantity, line.Unit, line.PerRolls).Should().Be(("Sugar", 2m, "tbsp", 24));
        (await owner.GetStringAsync(editor)).Should().MatchRegex("name=\"Input.RecipeMakes\"\\s+value=\"24\"");
        (await factory.QueryDbAsync(db => db.PantryItems.SingleAsync())).Unit.Should().Be("tbsp", "it is filled in next time");
    }

    [Test]
    public async Task LinesForDifferentNumbersOfRollsAreShownForTheSame()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Classic", 500);
        await factory.WithDbAsync(async db =>
        {
            db.ProductIngredients.AddRange(
                new ProductIngredient { ProductId = id, Name = "Flour", Quantity = 4, PerRolls = 12, SortOrder = 0 },
                new ProductIngredient { ProductId = id, Name = "Sugar", Quantity = 1, PerRolls = 12, SortOrder = 1 },
                new ProductIngredient { ProductId = id, Name = "Syrup", Quantity = 1.25m, PerRolls = 6, SortOrder = 2 });
            await db.SaveChangesAsync();
        });

        string page = await owner.GetStringAsync($"/Owner/ProductEdit/{id}");

        page.Should().MatchRegex("name=\"Input.RecipeMakes\"\\s+value=\"12\"");
        page.Should().MatchRegex("name=\"Input.RecipeIngredients\\[2\\].Quantity\"\\s+value=\"2.5\"");
    }

    [Test]
    public async Task ASharedPartCountsInTheCostOfABakeThatUsesIt()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Classic", 500);
        await SeedPricesAsync(factory);
        var dough = new Dictionary<string, string> { ["Input.Name"] = "Dough", ["Input.RecipeMakes"] = "12" };
        AddRows(dough, ("Eggs", "6", "each"));

        using HttpResponseMessage added = await owner.PostFormAsync(Part, dough);

        added.Location().Should().StartWith("/Owner/Cookbook");
        int partId = (await factory.QueryDbAsync(db => db.RecipeParts.SingleAsync())).Id;
        using HttpResponseMessage twice = await owner.PostFormAsync(Part, new Dictionary<string, string> { ["Input.Name"] = "dough" });
        (await twice.Content.ReadAsStringAsync()).Should().Contain("You already have dough");

        string editor = $"/Owner/ProductEdit/{id}";
        Dictionary<string, string> fields = Bake(id, ("Sugar", "12", "oz"));
        fields["Input.RecipeMakes"] = "12";
        fields["Input.PartIds"] = partId.ToString();
        fields["Input.CostFromRecipe"] = "true";
        fields["Input.UnitCost"] = "3.00";
        await owner.PostFormAsync(editor, fields);

        Product bake = await BakeAsync(factory);
        bake.Parts.Should().ContainSingle().Which.Name.Should().Be("Dough");
        bake.UnitCostCents.Should().Be(40, "an ounce of sugar and half an egg are 20 cents each");
        (await owner.GetStringAsync(editor)).Should().Contain("About $0.40 each");
        (await owner.GetStringAsync($"{Part}/{partId}")).Should().Contain("Used in: Classic");

        AddRows(dough, ("Eggs", "12", "each"));
        await owner.PostFormAsync($"{Part}/{partId}", dough);
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().NotContain("check the allergens", "it is still only eggs");
        (await BakeAsync(factory)).UnitCostCents.Should().Be(60, "changing the dough changes the bake");

        await owner.PostEmptyFormAsync($"{Part}/{partId}", $"{Part}/{partId}?handler=Delete");
        bake = await BakeAsync(factory);
        bake.Parts.Should().BeEmpty();
        bake.UnitCostCents.Should().Be(20);
    }

    [Test]
    public async Task TheCookbookEditsARecipeWithoutTouchingTheProduct()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Classic", 500);
        await factory.WithDbAsync(async db =>
        {
            db.RecipeParts.Add(new RecipePart { Name = "Plain dough", Lines = [new RecipePartIngredient { Name = "Flour", Quantity = 4 }] });
            await db.SaveChangesAsync();
        });
        int partId = (await factory.QueryDbAsync(db => db.RecipeParts.SingleAsync())).Id;
        var fields = new Dictionary<string, string> { ["Input.PartIds"] = partId.ToString(), ["Input.Allergens"] = "Wheat" };
        AddRows(fields, ("Sugar", "2", "cups"));

        using HttpResponseMessage saved = await owner.PostFormAsync($"/Owner/BakeRecipe/{id}", fields);

        saved.Location().Should().StartWith("/Owner/Cookbook");
        Product bake = await BakeAsync(factory);
        (bake.Name, bake.PriceCents, bake.Allergens, bake.Parts.Single().Name, bake.RecipeIngredients.Single().Name)
            .Should().Be(("Classic", 500, "Wheat", "Plain dough", "Sugar"));
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("Used in Classic");
        (await owner.GetStringAsync($"{Part}?copy={partId}")).Should().Contain("Plain dough copy").And.Contain("value=\"Flour\"");

        var dough = new Dictionary<string, string> { ["Input.Name"] = "Plain dough" };
        AddRows(dough, ("Flour", "4", "cups"), ("Walnuts", "1", "cups"));
        await owner.PostFormAsync($"{Part}/{partId}", dough);
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("check the allergens of Classic");
        using HttpResponseMessage gone = await owner.GetAsync("/Owner/BakeRecipe/999");
        gone.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
    }

    [Test]
    public async Task ANewBakesCostComesFromItsRecipeUnlessTurnedOff()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Classic", 500);
        const string ticked = "<input[^>]*checked=\"checked\"[^>]*name=\"Input.CostFromRecipe\"";

        (await owner.GetStringAsync("/Owner/ProductEdit")).Should().MatchRegex(ticked).And.Contain("Shows up once the bake has a recipe.");
        (await owner.GetStringAsync($"/Owner/ProductEdit/{id}")).Should().NotMatchRegex(ticked, "a saved bake keeps its choice");
    }

    [Test]
    public async Task ABakesTypeIsSavedAndStaysOffTheShop()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Classic", 500);
        string editor = $"/Owner/ProductEdit/{id}";
        (await BakeAsync(factory)).Type.Should().Be(ProductType.CinnamonRoll);
        Dictionary<string, string> fields = Bake(id);

        fields["Input.Type"] = "99";
        using HttpResponseMessage unknown = await owner.PostFormAsync(editor, fields);
        (await unknown.Content.ReadAsStringAsync()).Should().Contain("is invalid.");

        fields["Input.Type"] = ((int)ProductType.DinnerRoll).ToString();
        await owner.PostFormAsync(editor, fields);

        (await BakeAsync(factory)).Type.Should().Be(ProductType.DinnerRoll);
        (await owner.GetStringAsync(editor)).Should().MatchRegex("selected=\"selected\" value=\"1\">Dinner roll");
        (await factory.CreateBrowser().GetStringAsync("/")).Should().NotContain("Dinner roll");
    }

    [Test]
    public async Task NewPartsAreSavedWithTheBake()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Classic", 500);
        string editor = $"/Owner/ProductEdit/{id}";
        Dictionary<string, string> fields = Bake(id);
        fields["Input.NewParts[0].Kind"] = RecipePartKinds.Icing;
        fields["Input.NewParts[0].Name"] = "";
        fields["Input.NewParts[0].RecipeMakes"] = "24";
        fields["Input.NewParts[0].RecipeIngredients[0].Name"] = "Powdered sugar";
        fields["Input.NewParts[0].RecipeIngredients[0].Quantity"] = "2";
        fields["Input.NewParts[0].RecipeIngredients[0].Unit"] = "cups";

        using HttpResponseMessage nameless = await owner.PostFormAsync(editor, fields);

        (await nameless.Content.ReadAsStringAsync()).Should().Contain("Give it a name.").And.Contain("value=\"Powdered sugar\"");
        (await factory.QueryDbAsync(db => db.RecipeParts.CountAsync())).Should().Be(0);

        fields["Input.NewParts[0].Name"] = "Vanilla icing";
        using HttpResponseMessage saved = await owner.PostFormAsync(editor, fields);

        saved.Location().Should().Be("/Owner/Products");
        RecipePart icing = await factory.QueryDbAsync(db => db.RecipeParts.Include(p => p.Lines).Include(p => p.Products).SingleAsync());
        (icing.Name, icing.Kind, icing.Products.Single().Id, icing.Lines.Single().PerRolls).Should().Be(("Vanilla icing", RecipePartKinds.Icing, id, 24));
        using HttpResponseMessage again = await owner.PostFormAsync(editor, fields);
        (await again.Content.ReadAsStringAsync()).Should().Contain("You already have Vanilla icing.");
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("Vanilla icing");
    }

    [Test]
    public async Task AMissingPriceLeavesTheCostEmpty()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Classic", 500);
        await SeedPricesAsync(factory);
        string editor = $"/Owner/ProductEdit/{id}";
        Dictionary<string, string> fields = Bake(id, ("Sugar", "12", "oz"), ("Yeast", "2", "tsp"));
        fields["Input.CostFromRecipe"] = "true";

        await owner.PostFormAsync(editor, fields);

        (await BakeAsync(factory)).UnitCostCents.Should().BeNull();
        (await owner.GetStringAsync(editor)).Should().Contain("Add a price for Yeast");
    }

    [Test]
    public async Task ATypedCostStaysUntilTheRecipeHasAllItsPrices()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Classic", 500);
        await SeedPricesAsync(factory);
        await factory.WithDbAsync(db => db.Products.ExecuteUpdateAsync(p => p.SetProperty(x => x.UnitCostCents, 180)));
        Dictionary<string, string> fields = Bake(id, ("Yeast", "2", "tsp"));
        fields["Input.CostFromRecipe"] = "true";

        await owner.PostFormAsync($"/Owner/ProductEdit/{id}", fields);

        Product bake = await BakeAsync(factory);
        (bake.UnitCostCents, bake.CostFromRecipe).Should().Be((180, false));
        (await owner.GetStringAsync("/Owner/Products")).Should().Contain("It still costs you $1.80").And.Contain("check its allergens");
    }

    [Test]
    public async Task ABadRowSaysSoAndNothingIsSaved()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Classic", 500);

        using HttpResponseMessage bake = await owner.PostFormAsync($"/Owner/ProductEdit/{id}", Bake(id, ("Sugar", "1", "cups"), ("", "2", "cups")));
        var dough = new Dictionary<string, string> { ["Input.Name"] = "Dough" };
        AddRows(dough, ("Flour", "0", "cups"));
        using HttpResponseMessage part = await owner.PostFormAsync(Part, dough);

        (await bake.Content.ReadAsStringAsync()).Should().Contain("Enter an ingredient name or remove this row.");
        (await part.Content.ReadAsStringAsync()).Should().Contain("Enter a quantity greater than 0.");
        (await BakeAsync(factory)).RecipeIngredients.Should().BeEmpty();
        (await factory.QueryDbAsync(db => db.RecipeParts.CountAsync())).Should().Be(0);
        (await factory.QueryDbAsync(db => db.PantryItems.CountAsync())).Should().Be(0);
    }
}
