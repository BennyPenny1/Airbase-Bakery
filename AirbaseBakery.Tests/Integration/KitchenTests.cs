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
    public async Task CustomerNotesShowWithEveryBakeInTheirOrder()
    {
        using StoreFactory factory = await WithOrderAsync();
        await factory.WithDbAsync(async db =>
        {
            Order first = await db.Orders.Include(o => o.Items).SingleAsync();
            first.GuestName = "Icing Ivy";
            first.CustomerNotes = "Icing on the side";
            first.Items.First(i => i.ProductId != null).Notes = [new ItemNote(2, "Pecans on top")];
            db.Orders.Add(new Order
            {
                CustomerId = "cust2", GuestName = "Unpaid Uma", CustomerNotes = "Extra pecans", PickupDate = StoreFactory.OpenPickupDate, PaymentStatus = PaymentStatuses.Pending,
                Items = [new OrderItem { ProductId = first.Items.First(i => i.ProductId != null).ProductId, ProductName = "Classic Roll", Quantity = 6, UnitPriceCents = 500 }]
            });
            foreach (string customer in new[] { "cust3", "cust3", "cust4" })
            {
                db.Orders.Add(new Order
                {
                    CustomerId = customer, GuestName = "Twice Tia", GuestEmail = $"{customer}@example.com", CustomerNotes = "Nut allergy", PickupDate = StoreFactory.OpenPickupDate, PaymentStatus = PaymentStatuses.Paid,
                    Items = [new OrderItem { ProductId = first.Items.First(i => i.ProductId != null).ProductId, ProductName = "Classic Roll", Quantity = 5, UnitPriceCents = 500, Notes = [new ItemNote(1, "Extra icing")] }]
                });
            }

            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        foreach (string page in new[] { "/Owner/Planner?date=2099-01-01", Kitchen })
        {
            string html = await owner.GetStringAsync(page);
            html.Should().Contain("Icing Ivy (24)").And.Contain("Icing Ivy (1)", "a bake outside the catalog has notes too")
                .And.Contain(">2 of them: Pecans on top", "a note can be for just some of a bake")
                .And.Contain("Icing on the side").And.NotContain("Extra pecans", "that order isn't paid")
                .And.Contain("Twice Tia (10)", "one customer's orders go together").And.Contain(">2 of them: Extra icing")
                .And.Contain("Twice Tia (5)", "someone else with the same name stays apart").And.Contain(">1 of them: Extra icing");
        }
        (await owner.GetStringAsync("/Owner/Labels?date=2099-01-01")).Should().Contain("2 of 24 Classic Roll: Pecans on top");
        (await owner.GetStringAsync("/Owner/Kitchen?bake=1")).Should().NotContain("Icing on the side", "that isn't for anyone's order");
    }

    [Test]
    public async Task TheMenuHasOneWayInAndEachStepLeadsToTheNext()
    {
        using StoreFactory factory = await WithOrderAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string bake = await owner.GetStringAsync("/Owner/Planner");
        bake.Should().Contain("<span>Fill orders</span>").And.Contain("Next: box the orders").And.Contain("See the order").And.NotContain("<span>Orders</span>");
        (await owner.GetStringAsync("/Owner/Labels?date=2099-01-01")).Should().Contain("Next: pickup");
    }

    [Test]
    public async Task PickupFindsAnOrderByNameOrScanAndCarriesOnScanning()
    {
        using StoreFactory factory = await WithOrderAsync();
        var date = new DateOnly(2099, 1, 1);
        await factory.WithDbAsync(async db =>
        {
            db.Orders.AddRange(For("Twin Tia", date), For("Twin Tom", date), For("Later Lee", new DateOnly(2099, 4, 4)), For("Unpaid Uma", date, PaymentStatuses.Pending));
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string page = "/Owner/VerifyOrder?date=2099-01-01";

        HttpResponseMessage start = await owner.GetAsync(page);
        start.Headers.GetValues("Permissions-Policy").Single().Should().Contain("camera=(self)");
        (await start.Content.ReadAsStringAsync()).Should().Contain("Scan QR code").And.Contain("data-pickup-scan=\"false\"");
        (await owner.GetStringAsync($"{page}&scan=true")).Should().Contain("data-pickup-scan=\"true\"");
        (await owner.GetStringAsync($"{page}&code=twin")).Should().Contain("Which one?").And.Contain("Twin Tia").And.Contain("Twin Tom").And.NotContain("Mark as picked up");
        (await owner.GetStringAsync($"{page}&code=twin+tom")).Should().Contain("Mark as picked up").And.NotContain("Which one?");
        (await owner.GetStringAsync($"{page}&code=later")).Should().Contain("Mark as picked up", "someone can come on the wrong day").And.Contain("not today");
        (await owner.GetStringAsync($"{page}&code=unpaid")).Should().Contain("No order found");

        static Order For(string name, DateOnly day, string status = PaymentStatuses.Paid) => new()
        {
            CustomerId = Order.GuestPrefix + name, GuestName = name, PickupDate = day, PaymentStatus = status,
            Items = [new OrderItem { ProductName = "Classic Roll", Quantity = 2, UnitPriceCents = 425 }]
        };
    }

    [Test]
    public async Task PrivatePickupsAreListedTogetherOnTheirDateEvenBeforeTheyArePaid()
    {
        using StoreFactory factory = await WithOrderAsync();
        var own = new DateOnly(2099, 3, 5);
        await factory.WithDbAsync(async db =>
        {
            await AddAsync(new DateOnly(2099, 1, 1), "Paid Pat", PaymentStatuses.Paid, CustomRequestStatuses.Paid, "Main gate");
            await AddAsync(new DateOnly(2099, 1, 1), "Baker Bo", PaymentStatuses.Paid, CustomRequestStatuses.Paid, null);
            await AddAsync(new DateOnly(2099, 1, 1), "Unpaid Uma", PaymentStatuses.Pending, CustomRequestStatuses.Quoted, null);
            await AddAsync(new DateOnly(2099, 1, 1), "Paid Quinn", PaymentStatuses.Paid, CustomRequestStatuses.Paid, "Library");
            await AddAsync(own, "Waiting Wren", PaymentStatuses.Pending, CustomRequestStatuses.Quoted, "Chapel");
            await AddAsync(own, "Declined Drew", PaymentStatuses.Pending, CustomRequestStatuses.RejectedByCustomer, "Nowhere");

            async Task AddAsync(DateOnly date, string name, string payment, string status, string? place)
            {
                var request = new CustomRequest
                {
                    Name = name, Email = "private@example.com", Description = "Rolls", Status = status, CreatedAt = DateTimeOffset.UtcNow,
                    ApprovedPickupDate = date, ApprovedPickupWindow = place is null ? null : "2:00 PM", ApprovedPickupLocation = place,
                    RequestType = place is null ? CustomRequestTypes.CustomBake : CustomRequestTypes.CustomDate
                };
                db.CustomRequests.Add(request);
                await db.SaveChangesAsync();
                var order = new Order
                {
                    CustomerId = string.Empty, PickupDate = date, CreatedAt = DateTimeOffset.UtcNow, PaymentStatus = payment,
                    IsCustomOrder = true, CustomRequestId = request.Id,
                    Items = [new OrderItem { ProductName = "Party rolls", Quantity = 7, UnitPriceCents = 300 }]
                };
                db.Orders.Add(order);
                await db.SaveChangesAsync();
                request.OrderId = order.Id;
                await db.SaveChangesAsync();
            }
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        foreach (string page in new[] { "Planner?date", "Labels?date", "VerifyOrder?date", "Orders?pickupDate" })
        {
            (await owner.GetStringAsync($"/Owner/{page}=2099-01-01")).Should().Contain("Private pickups").And.Contain(">2 orders<", "a custom bake at the usual time is one of the usual orders")
                .And.Contain("Paid Pat").And.Contain("Main gate").And.Contain("Paid Quinn").And.Contain("Library").And.Contain("Unpaid Uma").And.Contain("Not paid yet, so not counted")
                .And.Contain("not paid yet", "its date can be chosen").And.NotContain("Waiting Wren");
        }

        (await owner.GetStringAsync("/Owner/Planner?date=2099-01-01")).Should().Contain("Party rolls");
        (await owner.GetStringAsync("/Owner/Planner?date=2099-03-05")).Should().Contain("Waiting Wren").And.Contain("Chapel")
            .And.Contain("Not paid yet, so not counted").And.NotContain("No orders<", "this date was never opened to everyone").And.NotContain("Declined Drew").And.NotContain("Party rolls");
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
