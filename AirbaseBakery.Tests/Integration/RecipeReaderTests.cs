using System.Net;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

[Category("Integration")]
public class RecipeReaderTests
{
    private static readonly byte[] Photo = [1, 2, 3];

    [Test]
    public async Task APhotoOfARecipeIsReadAndWhatCannotBeAddedIsSaid()
    {
        await using var app = new StoreFactory();
        await AddFlourAsync(app);
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();
        RecipeReader reader = await ReaderAsync(scope, fake);
        fake.Answer = """
            {"rolls":12,"parts":[{"kind":"Whole","name":null,"sameAs":null,"rolls":null,"lines":[
              {"name":"bread flour","quantity":4.5,"unit":"cups","category":"Other"},
              {"name":"Eggs","quantity":2,"unit":"each","category":"Dairy"},
              {"name":"","quantity":1,"unit":"cups","category":"Baking"},
              {"name":"Salt","quantity":0,"unit":"tsp","category":"Baking"},
              {"name":"Sugar","quantity":1,"unit":"handfuls","category":"Baking"},
              {"name":"Yeast","quantity":1,"unit":"tsp","category":"Somewhere"}]}],
             "skipped":["pinch of nutmeg"],"note":" Only the dough, as you asked. "}
            """;

        RecipeRead read = await reader.ReadRecipeAsync("Only the dough", Photo, false, CancellationToken.None);

        fake.Body.Should().Contain("Only the dough");
        read.Rolls.Should().Be(12);
        read.Note.Should().Be("Only the dough, as you asked.");
        read.Lines.Should().Equal(
            new RecipeReadLine("Bread Flour", 4.5m, "cups", IngredientCategories.Baking),
            new RecipeReadLine("Eggs", 2m, "each", IngredientCategories.Dairy),
            new RecipeReadLine("Yeast", 1m, "tsp", IngredientCategories.Baking));
        read.Skipped.Should().Equal("pinch of nutmeg", "Salt", "Sugar");
        fake.Body.Should().Contain(Convert.ToBase64String(Photo)).And.Contain("image/webp").And.Contain("Bread Flour");
    }

    [Test]
    public async Task ABakesPartsAreLinkedToTheOnesTheOwnerHas()
    {
        await using var app = new StoreFactory();
        await app.WithDbAsync(async db =>
        {
            db.RecipeParts.AddRange(
                Part("Plain dough", RecipePartKinds.Dough, ("Flour", 4m, "cups"), ("Eggs", 2m, "each")),
                Part("Vanilla icing", RecipePartKinds.Icing, ("Powdered sugar", 2m, "cups")));
            await db.SaveChangesAsync();
        });
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();
        RecipeReader reader = await ReaderAsync(scope, fake);
        fake.Answer = """
            {"rolls":24,"skipped":[],"parts":[
              {"kind":"Dough","name":"Roll dough","sameAs":"Plain dough","rolls":null,"lines":[
                {"name":"flour","quantity":8,"unit":"cups","category":"Baking"},{"name":"egg","quantity":4,"unit":"each","category":"Dairy"}]},
              {"kind":"Icing","name":"Vanilla icing","sameAs":"Vanilla icing","rolls":12,"lines":[
                {"name":"Powdered sugar","quantity":2,"unit":"cups","category":"Baking"},{"name":"Crushed cookies","quantity":1,"unit":"cups","category":"Baking"}]}]}
            """;

        RecipeRead read = await reader.ReadRecipeAsync(null, Photo, true, CancellationToken.None);

        fake.Body.Should().Contain("Plain dough (Dough), for 12 rolls: 4 cups Flour; 2 each Eggs");
        read.Parts.Should().HaveCount(2);
        (read.Parts[0].SameAs?.Name, read.Parts[0].Differs).Should().Be(("Plain dough", false), "it is twice as much for twice as many rolls");
        (read.Parts[1].SameAs, read.Parts[1].Name, read.Parts[1].Rolls).Should().Be((null, null, 12), "the cookies make it a new icing, whatever the AI says");
    }

    [TestCase("4", "Plain dough", false)]
    [TestCase("6", null, false)]
    public async Task HeadingsSplitAPastedRecipeWithoutAi(string cups, string? sameAs, bool differs)
    {
        await using var app = new StoreFactory();
        await app.WithDbAsync(async db =>
        {
            db.RecipeParts.Add(Part("Plain dough", RecipePartKinds.Dough, ("Flour", 4m, "cups")));
            await db.SaveChangesAsync();
        });
        using IServiceScope scope = app.Services.CreateScope();
        RecipeReader reader = new(new FakeAi().Helper(scope), scope.ServiceProvider.GetRequiredService<StoreDbContext>());

        RecipeRead read = await reader.ReadRecipeAsync(
            $"Makes 12\nFor the dough:\n{cups} cups flour\n1 cup water\nCream cheese icing:\n8 oz cream cheese", null, true, CancellationToken.None);

        read.Lines.Should().BeEmpty();
        read.Parts.Select(p => p.Kind).Should().Equal(RecipePartKinds.Dough, RecipePartKinds.Icing);
        (read.Parts[0].SameAs?.Name, read.Parts[0].Differs).Should().Be((sameAs, differs));
        read.Parts[1].Name.Should().Be("Cream cheese icing");
    }

    private static RecipePart Part(string name, string kind, params (string Name, decimal Quantity, string Unit)[] lines) => new()
    {
        Name = name, Kind = kind,
        Lines = lines.Select((l, i) => new RecipePartIngredient { Name = l.Name, Quantity = l.Quantity, Unit = l.Unit, PerRolls = 12, SortOrder = i }).ToList()
    };

    [Test]
    public async Task PastedTextIsStillReadWhenTheAiFails()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();
        RecipeReader reader = await ReaderAsync(scope, fake);
        fake.Status = HttpStatusCode.Unauthorized;

        RecipeRead read = await reader.ReadRecipeAsync("Makes 12\n2 cups flour", null, false, CancellationToken.None);

        read.Rolls.Should().Be(12);
        read.Lines.Should().Equal(new RecipeReadLine("flour", 2m, "cups", IngredientCategories.Baking));
        read.Problem.Should().Contain("refused the key");
    }

    [Test]
    public async Task AKeyThatStoppedWorkingIsExplained()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();
        RecipeReader reader = await ReaderAsync(scope, fake);
        fake.Status = HttpStatusCode.Unauthorized;

        Func<Task> read = () => reader.ReadRecipeAsync(null, Photo, false, CancellationToken.None);

        (await read.Should().ThrowAsync<AiException>()).WithMessage("*refused the key*");
    }

    [Test]
    public async Task AnUnfinishedAnswerIsNotUsed()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();
        RecipeReader reader = await ReaderAsync(scope, fake);
        fake.Answer = """{"rolls":12,"parts":[{"kind":"Whole","name":null,"sameAs":null,"rolls":null,"lines":[{"name":"Flour","quantity":1,"unit":"cups","category":"Baking"}]}],"skipped":[]}""";
        fake.Finishes = false;

        Func<Task> read = () => reader.ReadRecipeAsync(null, Photo, false, CancellationToken.None);

        (await read.Should().ThrowAsync<AiException>()).WithMessage("*can't be read*");
    }

    [Test]
    public async Task APhotoNeedsTheAiHelper()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<RecipeReader>();

        Func<Task> read = () => reader.ReadRecipeAsync(null, Photo, false, CancellationToken.None);

        (await reader.IsOnAsync()).Should().BeFalse();
        (await read.Should().ThrowAsync<AiException>()).WithMessage("*isn't set up yet*");
    }

    [Test]
    public async Task AReceiptOnlyGivesPricesOfKnownIngredients()
    {
        await using var app = new StoreFactory();
        await AddFlourAsync(app);
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();
        RecipeReader reader = await ReaderAsync(scope, fake);
        fake.Answer = """
            {"prices":[
              {"name":"bread flour","amount":5,"unit":"lbs","price":4.99},
              {"name":"Batteries","amount":null,"unit":null,"price":7.5},
              {"name":"Bread Flour","amount":null,"unit":null,"price":5000}]}
            """;

        (await reader.ReadReceiptAsync(Photo, CancellationToken.None)).Should().Equal(new ReceiptPrice("Bread Flour", 5m, "lbs", 4.99m));
    }

    [Test]
    public async Task OnlyTheOwnerCanPost()
    {
        await using var app = new StoreFactory();
        using HttpClient visitor = app.CreateBrowser();
        using HttpClient owner = await app.CreateOwnerBrowserAsync();

        (await PostAsync(visitor, "2 cups flour", await visitor.TokenAsync("/Contact"))).StatusCode.Should().NotBe(HttpStatusCode.OK);
        (await PostAsync(owner, "2 cups flour", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the form token is missing");

        string token = await owner.TokenAsync("/Owner/SiteContent");
        HttpResponseMessage read = await PostAsync(owner, "2 cups flour", token);
        read.StatusCode.Should().Be(HttpStatusCode.OK);
        (await read.Content.ReadAsStringAsync()).Should().Be("""{"rolls":null,"parts":[],"lines":[{"name":"flour","quantity":2,"unit":"cups","category":"Baking"}],"skipped":[],"problem":null,"note":null}""");

        HttpResponseMessage nothing = await PostAsync(owner, "hello", token);
        nothing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await nothing.Content.ReadAsStringAsync()).Should().Contain("\"error\":\"No ingredients could be read");
    }

    private static Task AddFlourAsync(StoreFactory app) => app.WithDbAsync(async db =>
    {
        db.PantryItems.Add(new PantryItem { Name = "Bread Flour" });
        await db.SaveChangesAsync();
    });

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string text, string? token)
    {
        using var form = new MultipartFormDataContent { { new StringContent(text), "message" } };
        if (token is not null)
        {
            form.Add(new StringContent(token), "__RequestVerificationToken");
        }

        return await client.PostAsync("/owner/read-recipe", form);
    }

    private static async Task<RecipeReader> ReaderAsync(IServiceScope scope, FakeAi fake) =>
        new(await fake.TurnedOnAsync(scope), scope.ServiceProvider.GetRequiredService<StoreDbContext>());
}
