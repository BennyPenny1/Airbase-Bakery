using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

/// <summary>Long lists of ingredients split into parts, as the AI suggests.</summary>
[Category("Integration")]
[Category("Owner")]
public class RecipeSplitterTests
{
    /// <summary>A bake whose lines are 1 to 6, and a short one that is never sent.</summary>
    private static async Task<StoreFactory> WithBakesAsync(FakeAi? ai = null)
    {
        var factory = new StoreFactory(ai: ai);
        int id = await factory.SeedProductAsync("Maple Bacon", 500);
        int cookie = await factory.SeedProductAsync("Short Cookie", 300);
        await factory.WithDbAsync(async db =>
        {
            string[] names = ["Flour", "Eggs", "Butter", "Powdered sugar", "Butter", "Bacon"];
            db.ProductIngredients.AddRange(names.Select((n, i) => new ProductIngredient { ProductId = id, Name = n, Quantity = i + 1.5m, Unit = "cups", PerRolls = 24, SortOrder = i }));
            await db.SaveChangesAsync();
            db.ProductIngredients.Add(new ProductIngredient { ProductId = cookie, Name = "Oats", Quantity = 1, Unit = "cups" });
            db.RecipeParts.Add(new RecipePart { Name = "Maple icing", Kind = RecipePartKinds.Icing });
            await db.SaveChangesAsync();
        });
        return factory;
    }

    private static async Task<RecipeSplitter> SplitterAsync(IServiceScope scope, FakeAi fake)
    {
        var db = scope.ServiceProvider.GetRequiredService<StoreDbContext>();
        return new RecipeSplitter(await fake.TurnedOnAsync(scope), db, new Pantry(db));
    }

    [Test]
    public async Task IngredientsMoveToTheirPartsWithTheSameAmounts()
    {
        using StoreFactory factory = await WithBakesAsync();
        using IServiceScope scope = factory.Services.CreateScope();
        var fake = new FakeAi();
        RecipeSplitter splitter = await SplitterAsync(scope, fake);
        // It also uses a number twice, one that isn't there, a bake that wasn't asked about, and a kind that doesn't exist.
        fake.Answer = """
            {"bakes":[{"bake":1,"parts":[
              {"kind":"Dough","name":"Soft dough","ingredients":[1,2,3]},
              {"kind":"Icing","name":"maple icing","ingredients":[3,4,5,99]},
              {"kind":"Sauce","name":"Sauce","ingredients":[6]}]},
             {"bake":2,"parts":[{"kind":"Dough","name":"Oat dough","ingredients":[7]}]}]}
            """;

        IReadOnlyList<RecipeSplit> splits = await splitter.SuggestAsync();

        fake.Body.Should().Contain("Maple Bacon").And.NotContain("Short Cookie");
        RecipeSplit split = splits.Should().ContainSingle().Subject;
        split.Parts.Select(p => string.Join(',', p.LineIds)).Should().Equal("1,2,3", "4,5");
        (await factory.QueryDbAsync(db => db.ProductIngredients.CountAsync())).Should().Be(7, "it is only a suggestion");

        (await splitter.ApplyAsync(splits)).Should().Equal("Maple Bacon");
        (await splitter.ApplyAsync(splits)).Should().BeEmpty("it was already done");

        Product bake = await factory.QueryDbAsync(db => db.Products.Include(p => p.RecipeIngredients).Include(p => p.Parts).ThenInclude(p => p.Lines).SingleAsync(p => p.Id == 1));
        bake.RecipeIngredients.Select(l => l.Name).Should().Equal("Bacon");
        bake.Parts.Select(p => p.Name).Should().BeEquivalentTo("Soft dough", "maple icing (Maple Bacon)");
        bake.Parts.Single(p => p.Kind == RecipePartKinds.Icing).Lines.OrderBy(l => l.SortOrder).Select(l => (l.Name, l.Quantity, l.Unit, l.PerRolls))
            .Should().Equal(("Powdered sugar", 4.5m, "cups", 24), ("Butter", 5.5m, "cups", 24));
    }

    [Test]
    public async Task ABakeThatIsOnePartIsNotSuggested()
    {
        using StoreFactory factory = await WithBakesAsync();
        using IServiceScope scope = factory.Services.CreateScope();
        var fake = new FakeAi();
        RecipeSplitter splitter = await SplitterAsync(scope, fake);
        fake.Answer = """{"bakes":[{"bake":1,"parts":[{"kind":"Dough","name":"All of it","ingredients":[1,2,3,4,5,6]}]}]}""";

        (await splitter.SuggestAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task TheSuggestionIsShownToCheckFirst()
    {
        var fake = new FakeAi();
        using StoreFactory factory = await WithBakesAsync(fake);
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            await fake.TurnedOnAsync(scope);
        }

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        fake.Answer = """{"bakes":[{"bake":1,"parts":[{"kind":"Dough","name":"Soft <b>dough</b>","ingredients":[1,2,3]},{"kind":"Icing","name":"Extra long brown butter salted caramel icing","ingredients":[4,5]}]}]}""";
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("Look at 1 recipe");

        HttpResponseMessage answer = await owner.PostFormAsync("/Owner/Cookbook", [], "/Owner/RecipeSplit?handler=Look");
        string page = await answer.Content.ReadAsStringAsync();

        page.Should().Contain("Check that each ingredient is in the right part").And.Contain("Soft &lt;b&gt;dough&lt;/b&gt;").And.Contain("Stays only in this bake:</strong> 6 \u00bd cups Bacon".Replace("\u00bd", "&#xBD;"));
        page.Should().Contain("name=\"Splits[0].Parts[1].LineIds\" value=\"5\"");
        if (Environment.GetEnvironmentVariable("SAVE_PAGE") is { } path)
        {
            await File.WriteAllTextAsync(path, page);
        }

        fake.Answer = """{"bakes":[]}""";
        await owner.PostFormAsync("/Owner/Cookbook", [], "/Owner/RecipeSplit?handler=Look");
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("The AI found no recipes to split");
    }

    [Test]
    public async Task OnlyTickedRecipesAreSplitAndTheAiHasToBeOn()
    {
        using StoreFactory factory = await WithBakesAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string page = "/Owner/RecipeSplit";
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("Split with AI").And.Contain("Turn on the AI helper").And.MatchRegex("<button[^>]*disabled[^>]*>(Look at|Split with AI)");
        (await owner.GetStringAsync("/Owner/ProductEdit")).Should().MatchRegex("<button[^>]*data-recipe-describe[^>]*disabled", "it is grayed out, not hidden")
            .And.MatchRegex("<button[^>]*data-recipe-photo-button[^>]*disabled");
        (await owner.GetAsync(page)).Location().Should().Be("/Owner/Cookbook", "opening it never asks the AI");
        var fields = new Dictionary<string, string>
        {
            ["Splits[0].BakeId"] = "1", ["Splits[0].Parts[0].Kind"] = "Dough", ["Splits[0].Parts[0].Name"] = "My dough", ["Splits[0].Parts[0].LineIds"] = "1"
        };

        await owner.PostFormAsync("/Owner/Cookbook", fields, page);
        (await factory.QueryDbAsync(db => db.RecipeParts.CountAsync())).Should().Be(1, "it isn't ticked");
        fields["Splits[0].Use"] = "true";
        await owner.PostFormAsync("/Owner/Cookbook", fields, page);

        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("Split into parts: Maple Bacon").And.Contain("My dough");
        await owner.PostFormAsync("/Owner/Cookbook", [], page + "?handler=Look");
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("The AI helper isn&#x27;t set up yet");
    }
}
