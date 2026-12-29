using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Owner")]
public class OwnerProductTests
{
    private static async Task<HttpResponseMessage> AddProductWithPhotoAsync(HttpClient client) =>
        await client.PostMultipartAsync(
            "/Owner/ProductEdit",
            new Dictionary<string, string>
            {
                ["Input.Name"] = "Fresh roll",
                ["Input.Description"] = "Tasty",
                ["Input.Price"] = "5.50",
                ["Input.IsArchived"] = "false"
            },
            ("Input.NewMedia", await TestIcons.PngAsync(), "roll.png"));

    private static Dictionary<string, string> SaleFields() =>
        new()
        {
            ["Input.Name"] = "Sale roll", ["Input.Price"] = "5.00", ["Input.MinimumQuantity"] = "1",
            ["Input.IsArchived"] = "false", ["Input.SaleEnabled"] = "true", ["Input.SalePrice"] = "3.50",
            ["Input.SaleStartDate"] = "2030-06-02", ["Input.SaleEndDate"] = "2030-06-05"
        };

    [Test]
    public async Task OwnerAddsAProductWithAPhotoAndItAppearsInTheCatalog()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage added = await AddProductWithPhotoAsync(client);

        added.Location().Should().Be("/Owner/Products");
        Product product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.PriceCents.Should().Be(550);
        product.ImagePath.Should().NotBeNull();
        (await factory.CreateBrowser().GetStringAsync("/Catalog")).Should().Contain("Fresh roll").And.Contain("$5.50");
    }

    [TestCase(null, true)]
    [TestCase("true", false)]
    public async Task ABakeIsOnlyArchivedWhenAsked(string? archive, bool shown)
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        var fields = new Dictionary<string, string>(SaleFields());
        fields.Remove("Input.IsArchived");
        if (archive is not null)
        {
            fields["Input.IsArchived"] = archive;
        }

        await client.PostMultipartAsync("/Owner/ProductEdit", fields, ("Input.NewMedia", await TestIcons.PngAsync(), "roll.png"));

        Product product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.IsAvailable.Should().Be(shown);
        string list = await client.GetStringAsync("/Owner/Products");
        list.Should().Contain(product.Name, "the owner always sees it").And.Contain(shown ? ">Archive</button>" : ">Unarchive</button>");
        (await factory.CreateBrowser().GetStringAsync("/Catalog")).Contains(product.Name).Should().Be(shown);
    }

    [Test]
    public async Task ABakeWithoutAPhotoStaysArchived()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await client.PostFormAsync("/Owner/ProductEdit", SaleFields());

        int id = await factory.QueryDbAsync(db => db.Products.Select(p => p.Id).SingleAsync());
        (await client.GetStringAsync("/Owner/Products")).Should().Contain("Add a photo to unarchive it").And.MatchRegex("<button[^>]*disabled[^>]*>Unarchive</button>");
        await client.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Toggle&id={id}");
        (await factory.QueryDbAsync(db => db.Products.SingleAsync())).IsAvailable.Should().BeFalse();

        // One that was already showing before this rule
        await factory.WithDbAsync(db => db.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.IsAvailable, true).SetProperty(p => p.IsFavorite, true)));
        foreach (string page in new[] { "/", "/Catalog", "/CustomRequest" })
        {
            (await factory.CreateBrowser().GetStringAsync(page)).Should().NotContain("Sale roll", page);
        }
    }

    [Test]
    public async Task TheFirstPhotoBringsABakeBack()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await client.PostFormAsync("/Owner/ProductEdit", SaleFields());
        int id = await factory.QueryDbAsync(db => db.Products.Select(p => p.Id).SingleAsync());

        // The switch is on because it had no photo.
        var fields = new Dictionary<string, string>(SaleFields()) { ["Input.Id"] = id.ToString(), ["Input.IsArchived"] = "true" };
        await client.PostMultipartAsync($"/Owner/ProductEdit?id={id}", fields, ("Input.NewMedia", await TestIcons.PngAsync(), "roll.png"));
        (await factory.QueryDbAsync(db => db.Products.SingleAsync())).IsArchived.Should().BeFalse();

        // With a photo, archiving is her choice.
        await client.PostFormAsync($"/Owner/ProductEdit?id={id}", fields);
        (await factory.QueryDbAsync(db => db.Products.SingleAsync())).IsArchived.Should().BeTrue();
    }

    [TestCase("1", "2", 2, 2)]
    [TestCase("6", "2", 6, 2)]
    [TestCase("6", "", 6, 1)]
    public async Task ABakeCanBeSoldInSets(string smallest, string sets, int savedSmallest, int savedSets)
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        await client.PostFormAsync("/Owner/ProductEdit", new Dictionary<string, string>(SaleFields()) { ["Input.MinimumQuantity"] = smallest, ["Input.QuantityStep"] = sets });

        Product product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.MinimumQuantity.Should().Be(savedSmallest);
        product.QuantityStep.Should().Be(savedSets);
        string box = System.Text.RegularExpressions.Regex.Match(await client.GetStringAsync($"/Owner/ProductEdit?id={product.Id}"), "<input[^>]*Input.QuantityStep[^>]*>").Value;
        box.Should().Contain("Optional");
        (box.Contains("value=\"" + savedSets + "\"")).Should().Be(savedSets > 1, "blank means any amount");
    }

    [Test]
    public async Task TheDaysTotalHasToAddUpAndTheFormSaysWhatCustomersCanBuy()
    {
        using var factory = new StoreFactory();
        int id = await factory.SeedProductAsync("Tray roll", 300, minimumQuantity: 4, quantityStep: 4);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string wizard = "/Owner/PickupDateWizard";

        (await owner.GetStringAsync($"{wizard}?handler=Amounts&id={id}&Input.Products[0].MaxPerOrder=12")).Should().Be("Customers can order 4, 8 or 12.");
        (await owner.GetStringAsync($"{wizard}?handler=Amounts&id={id}&Input.Products[0].StockLimit=3")).Should().Be("Nobody can buy it, because the smallest order is 4.");
        (await owner.GetStringAsync("/Owner/ProductEdit?handler=Amounts&Input.MinimumQuantity=6&Input.QuantityStep=2")).Should().Be("Customers can order 6, 8, 10 and so on.");
        (await owner.GetStringAsync("/Owner/ProductEdit?handler=Amounts&Input.MinimumQuantity=6&Input.QuantityStep=4")).Should().Be("Customers can order 6, 10, 14 and so on.");

        Dictionary<string, string> day = new()
        {
            ["Input.Date"] = "2099-01-08", ["Input.StartTime"] = "09:00", ["Input.EndTime"] = "11:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
            ["Input.Products[0].ProductId"] = $"{id}", ["Input.Products[0].Selected"] = "true", ["Input.Products[0].MaxPerOrder"] = "10",
            ["Input.MaxTotalRolls"] = "13"
        };
        const string problem = "Orders of these bakes can't add up to 13. Make 12 or 16.";
        (await (await owner.PostFormAsync(wizard, day, wizard + "?handler=Total")).Content.ReadAsStringAsync()).Should().Be(problem);
        System.Net.WebUtility.HtmlDecode(await (await owner.PostFormAsync(wizard, day)).Content.ReadAsStringAsync()).Should().Contain(problem);

        day["Input.MaxTotalRolls"] = "12";
        (await owner.PostFormAsync(wizard, day)).StatusCode.Should().Be(System.Net.HttpStatusCode.Redirect, "a most per order of 10 only means orders stop at 8");
    }

    [Test]
    public async Task ACustomBakeGoesInTheCatalogAndOnTheDateWithoutLeavingThePage()
    {
        using var factory = new StoreFactory();
        int id = await factory.SeedProductAsync("Tray roll", 300);
        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(new CustomRequest { Name = "Kim", Email = "kim@example.com", Description = "A lemon roll", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        int request = await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.Id).SingleAsync());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string wizard = "/Owner/PickupDateWizard";
        (await owner.GetStringAsync(wizard)).Should().Contain("A lemon roll").And.Contain("Add to catalog");

        Dictionary<string, string> form = new()
        {
            ["Input.Date"] = "2099-01-08", ["Input.Location"] = "The blue gate",
            ["Input.Products[0].ProductId"] = $"{id}", [$"Input.NewBakes[{request}].Name"] = "tray ROLL"
        };
        string refused = await PostAsync();
        refused.Should().Contain("is already in your catalog").And.Contain("Enter a price between").And.Contain("The blue gate");

        (form[$"Input.NewBakes[{request}].Name"], form[$"Input.NewBakes[{request}].StandardPrice"]) = ("Lemon Roll", "4.50");
        string added = await PostAsync();
        added.Should().Contain("In your catalog as Lemon Roll.").And.Contain("The blue gate").And.NotContain("Add to catalog");
        await PostAsync();

        Product lemon = await factory.QueryDbAsync(db => db.Products.SingleAsync(p => p.Name == "Lemon Roll"));
        (lemon.PriceCents, lemon.IsArchived).Should().Be((450, true));
        added.Should().MatchRegex($"value=\"{lemon.Id}\" ?/>[\\s\\S]{{0,400}}checked=");
        (await factory.QueryDbAsync(db => db.PickupDays.AnyAsync(d => d.Date == new DateOnly(2099, 1, 8)))).Should().BeFalse("the date isn't saved yet");

        async Task<string> PostAsync() => System.Net.WebUtility.HtmlDecode(
            await (await owner.PostFormAsync(wizard, form, $"{wizard}?handler=AddBake&request={request}")).Content.ReadAsStringAsync());
    }

    [Test]
    public async Task ADayOnlyOffersToKeepABulkPriceTheBakeHas()
    {
        using var factory = new StoreFactory();
        int id = await factory.SeedProductAsync("Tray roll", 300);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/Owner/PickupDateWizard")).Should().NotContain("Not this day").And.Contain("prod-bulk-0");

        await factory.WithDbAsync(db => db.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.RollingPriceStartQuantity, 6).SetProperty(p => p.RollingAdditionalPriceCents, 200)));
        (await owner.GetStringAsync("/Owner/PickupDateWizard")).Should().Contain("Not this day").And.Contain("Usually $2.00 each after the first 6.");
        await factory.WithDbAsync(db => db.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.RollingPriceStartQuantity, (int?)null).SetProperty(p => p.RollingAdditionalPriceCents, (int?)null)));

        await owner.PostFormAsync("/Owner/PickupDateWizard", new()
        {
            ["Input.Date"] = "2099-01-08", ["Input.StartTime"] = "09:00", ["Input.EndTime"] = "11:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
            ["Input.Products[0].ProductId"] = $"{id}", ["Input.Products[0].Selected"] = "true", ["Input.Products[0].VolumePricingMode"] = "custom",
            ["Input.Products[0].RollingStartOverride"] = "4", ["Input.Products[0].RollingAdditionalPriceOverride"] = "2.50"
        });
        PickupDayItem item = await factory.QueryDbAsync(db => db.PickupDayItems.SingleAsync(i => i.PickupDay.Date == new DateOnly(2099, 1, 8)));
        (item.RollingPriceStartQuantityOverride, item.RollingAdditionalPriceCentsOverride).Should().Be((4, 250));
    }

    [Test]
    public async Task TheSmallestOrderIsWhereTheSetsStart()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        await client.PostFormAsync("/Owner/ProductEdit", new Dictionary<string, string>(SaleFields()) { ["Input.MinimumQuantity"] = "6", ["Input.QuantityStep"] = "4" });

        Product bake = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        (bake.Amounts.Smallest, bake.Amounts.AtLeast(7)).Should().Be((6, 10));
    }

    [Test]
    public async Task AddingABakeSaysSoAndTheSameOneCannotBeAddedTwice()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await AddProductWithPhotoAsync(client);
        (await client.GetStringAsync("/Owner/Products")).Should().Contain("Fresh roll is in your catalog").And.Contain("Just added");
        (await client.GetStringAsync("/Owner/Products")).Should().NotContain("is in your catalog", "it is only said once");

        using HttpResponseMessage again = await AddProductWithPhotoAsync(client);

        (await again.Content.ReadAsStringAsync()).Should().Contain("Fresh roll is already in your catalog");
        int id = (await factory.QueryDbAsync(db => db.Products.SingleAsync())).Id;
        using HttpResponseMessage edited = await client.PostMultipartAsync(
            $"/Owner/ProductEdit/{id}",
            new Dictionary<string, string> { ["Input.Id"] = id.ToString(), ["Input.Name"] = "Fresh Roll", ["Input.Price"] = "6", },
            null);
        edited.Location().Should().Be("/Owner/Products", "a bake can keep its own name");
    }

    [Test]
    public async Task ZeroPriceIsRejected()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Fresh roll", 550);

        using HttpResponseMessage invalid = await client.PostMultipartAsync(
            $"/Owner/ProductEdit/{id}",
            new Dictionary<string, string>
                { ["Input.Id"] = id.ToString(), ["Input.Name"] = "Fresh roll", ["Input.Price"] = "0", },
            null);

        invalid.StatusCode.Should().Be(HttpStatusCode.OK, "the form is shown again with the error");
        (await invalid.Content.ReadAsStringAsync()).Should().Contain("Enter a price between");
        (await factory.QueryDbAsync(db => db.Products.SingleAsync())).PriceCents.Should().Be(550);
    }

    [Test]
    public async Task HidingAProductRemovesItFromTheCatalog()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Fresh roll", 550);

        await client.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Toggle&id={id}");

        (await client.GetStringAsync("/Owner/Products")).Should().Contain("is archived");
        (await factory.CreateBrowser().GetStringAsync("/CustomRequest")).Should().NotContain("Fresh roll");
    }

    [Test]
    public async Task AnArchivedBakeStillSellsOnTheDatesItIsOn()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        int id = await factory.SeedProductAsync("Fresh roll", 550);

        await client.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Toggle&id={id}");

        System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/Owner/Products")).Should().Contain("It's still for sale on Thu, Jan 1");
        HttpClient customer = factory.CreateBrowser();
        (await customer.GetStringAsync("/Catalog")).Should().Contain("Fresh roll");
        (await customer.GetStringAsync("/CustomRequest")).Should().NotContain("Fresh roll");
    }

    [Test]
    public async Task DeletingAProductAlsoRemovesItsPhoto()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await AddProductWithPhotoAsync(client);
        Product product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        Directory.GetFiles(factory.ImageDirectory).Should().NotBeEmpty("the photo was stored");

        await client.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Delete&id={product.Id}");

        (await factory.QueryDbAsync(db => db.Products.CountAsync())).Should().Be(0);
        Directory.GetFiles(factory.ImageDirectory).Should().BeEmpty("the deleted bake's photo is removed too");
    }

    [Test]
    public async Task OwnerSchedulesASale()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage response =
            await client.PostFormAsync("/Owner/ProductEdit", SaleFields(), "/Owner/ProductEdit");

        response.Location().Should().Be("/Owner/Products");
        Product product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.SalePriceCents.Should().Be(350);
        product.SaleStartDate.Should().Be(new DateOnly(2030, 6, 2));
        product.SaleEndDate.Should().Be(new DateOnly(2030, 6, 5));
        (await client.GetStringAsync($"/Owner/ProductEdit/{product.Id}")).Should()
            .Contain("2030-06-02")
            .And.Contain("2030-06-05");
    }

    [Test]
    public async Task InvalidSaleIsRejectedAndTheExistingSaleIsKept()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await client.PostFormAsync("/Owner/ProductEdit", SaleFields(), "/Owner/ProductEdit");
        Product product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        string editor = $"/Owner/ProductEdit/{product.Id}";
        Dictionary<string, string> invalidSale = SaleFields();
        invalidSale["Input.Id"] = product.Id.ToString();
        invalidSale["Input.SalePrice"] = "5.00";
        invalidSale["Input.SaleEndDate"] = "2030-06-01";

        using HttpResponseMessage invalid = await client.PostFormAsync(editor, invalidSale, editor);

        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        (await invalid.Content.ReadAsStringAsync()).Should()
            .Contain("below the regular price")
            .And.Contain("on or after the start date");
        (await factory.QueryDbAsync(db => db.Products.SingleAsync())).SalePriceCents.Should().Be(350);
    }

    [Test]
    public async Task DisablingTheSaleClearsItsPriceAndDates()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await client.PostFormAsync("/Owner/ProductEdit", SaleFields(), "/Owner/ProductEdit");
        Product product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        string editor = $"/Owner/ProductEdit/{product.Id}";
        Dictionary<string, string> fields = SaleFields();
        fields["Input.Id"] = product.Id.ToString();
        fields["Input.SaleEnabled"] = "false";

        using HttpResponseMessage response = await client.PostFormAsync(editor, fields, editor);

        response.Location().Should().Be("/Owner/Products");
        product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.SalePriceCents.Should().BeNull();
        product.SaleStartDate.Should().BeNull();
        product.SaleEndDate.Should().BeNull();
    }

    /// <summary>Four bakes, reordered so the catalog order is Delta, Charlie, Bravo, Alpha.</summary>
    private static async Task<List<Product>> SeedReorderedBunsAsync(StoreFactory factory, HttpClient client)
    {
        await factory.WithDbAsync(async db =>
        {
            db.Products.AddRange(
                new[] { "Alpha bun", "Bravo bun", "Charlie bun", "Delta bun", }.Select(name =>
                    new Product { Name = name, PriceCents = 450, IsAvailable = true, ImagePath = "bun.png" }));
            await db.SaveChangesAsync();
        });
        List<Product> products = await factory.QueryDbAsync(db => db.Products.OrderBy(p => p.Name).ToListAsync());
        Dictionary<string, string> ranks = products.AsEnumerable()
            .Reverse()
            .Select((p, i) => (p.Id, Index: i))
            .ToDictionary(p => $"bakeIds[{p.Index}]", p => p.Id.ToString());
        (await client.PostFormAsync("/Owner/Products", ranks, "/Owner/Products?handler=Reorder")).Location()
            .Should()
            .Be("/Owner/Products");
        return products;
    }

    [Test]
    public async Task ReorderingBakesChangesTheirOrderInTheCatalog()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await SeedReorderedBunsAsync(factory, client);

        string catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");

        catalog.Should().Contain("Delta bun").And.Contain("Alpha bun");
        catalog.IndexOf("Delta bun", StringComparison.Ordinal)
            .Should()
            .BeLessThan(catalog.IndexOf("Alpha bun", StringComparison.Ordinal));
    }

    [Test]
    public async Task UpToFiveBakesCanBeFavoritesAndOnlyFavoritesLeadTheHomepage()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        List<Product> products = await SeedReorderedBunsAsync(factory, client);
        Product echo = new() { Name = "Echo bun", IsAvailable = true, ImagePath = "bun.png", PriceCents = 450, MinimumQuantity = 1, DisplayOrder = 4 };
        Product foxtrot = new() { Name = "Foxtrot bun", IsAvailable = true, ImagePath = "bun.png", PriceCents = 450, MinimumQuantity = 1, DisplayOrder = 5 };
        await factory.WithDbAsync(async db =>
        {
            db.Products.AddRange(echo, foxtrot);
            await db.SaveChangesAsync();
        });
        products.Add(echo);
        products.Add(foxtrot);

        foreach (Product product in products)
        {
            await client.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Favorite&id={product.Id}");
        }

        (await factory.QueryDbAsync(db => db.Products.CountAsync(p => p.IsFavorite))).Should().Be(5);
        Product sixth = products[5];
        string editor = $"/Owner/ProductEdit/{sixth.Id}";
        await client.PostFormAsync(
            editor,
            new Dictionary<string, string>
            {
                ["Input.Id"] = sixth.Id.ToString(), ["Input.Name"] = sixth.Name, ["Input.Price"] = "4.50",
                ["Input.MinimumQuantity"] = "1", ["Input.IsArchived"] = "false", ["Input.IsFavorite"] = "true"
            },
            editor);
        (await factory.QueryDbAsync(db => db.Products.SingleAsync(p => p.Id == sixth.Id))).IsFavorite.Should()
            .BeFalse("the editor cannot exceed five favorites either");

        string home = await factory.CreateBrowser().GetStringAsync("/");

        home.Should().Contain("Charlie bun").And.Contain("Alpha bun").And.NotContain("Foxtrot bun");
        home.IndexOf("Charlie bun", StringComparison.Ordinal)
            .Should()
            .BeLessThan(home.IndexOf("Alpha bun", StringComparison.Ordinal));
    }
}
