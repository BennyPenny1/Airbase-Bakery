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
    private const string Planner = "/Owner/Planner?date=2099-01-01";
    private const string Kitchen = "/Owner/Kitchen?date=2099-01-01&at=part-1";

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
    public async Task EachTicketOpensInKitchenModeWithItsAmountsStepsAndNotes()
    {
        using StoreFactory factory = await WithOrderAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync(Kitchen);

        page.Should().Contain("8 cups").And.Contain("Bread flour").And.Contain("Use warm milk").And.Contain("For 24 rolls");
        page.Should().NotContain("Put it together", "it shows one ticket");
        string planner = System.Net.WebUtility.HtmlDecode(await owner.GetStringAsync(Planner));
        planner.Should().Contain(Kitchen).And.Contain("/Owner/Kitchen?date=2099-01-01&at=bake-1").And.Contain("0 of 1 made").And.Contain("0 of 1 done")
            .And.Contain("Put it together", "the bake has no ingredients of its own, but still has to be baked");
        (await owner.GetStringAsync("/Owner/Kitchen?date=2099-01-01&at=bake-1")).Should().Contain("Put it together")
            .And.Contain(">Roll it up</span>").And.Contain(">Bake for 25 minutes</span>", "the typed numbers are left out").And.NotContain("Use warm milk");
        (await owner.GetAsync("/Owner/Kitchen?date=2099-01-01&at=part-99")).Location().Should().Be("/Owner/Planner?date=2099-01-01");
        (await owner.GetAsync("/Owner/Kitchen?date=2099-01-01")).Location().Should().Be("/Owner/Planner?date=2099-01-01");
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

        foreach (string page in new[] { Planner, Kitchen })
        {
            string html = await owner.GetStringAsync(page);
            html.Should().Contain("Icing Ivy (24)")
                .And.Contain(">2 of them: Pecans on top", "a note can be for just some of a bake")
                .And.Contain("Icing on the side").And.NotContain("Extra pecans", "that order isn't paid")
                .And.Contain("Twice Tia (10)", "one customer's orders go together").And.Contain(">2 of them: Extra icing")
                .And.Contain("Twice Tia (5)", "someone else with the same name stays apart").And.Contain(">1 of them: Extra icing");
        }
        (await owner.GetStringAsync(Planner)).Should().Contain("Icing Ivy (1)", "a bake outside the catalog has notes too");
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
    public async Task WhatACustomerAddsLaterIsHandedOverWithTheirFirstOrder()
    {
        using StoreFactory factory = await WithOrderAsync();
        var date = new DateOnly(2099, 1, 1);
        int first = 0, second = 0, sharedComputer = 0, refunded = 0;
        await factory.WithDbAsync(async db =>
        {
            Order a = For("Adding Ada", "ada@example.com", 6, "Nut allergy"), b = For("Adding Ada", "ADA@example.com", 2, "Nut allergy");
            Order c = For("Other Olly", "olly@example.com", 3, null), d = For("Adding Ada", "ada@example.com", 9, null);
            d.PaymentStatus = PaymentStatuses.Refunded;
            db.Orders.AddRange(a, b, c, d);
            await db.SaveChangesAsync();
            (first, second, sharedComputer, refunded) = (a.Id, b.Id, c.Id, d.Id);
            foreach (Order order in new[] { a, b, c, d })
            {
                order.GuestKey = $"key{order.Id}";
            }

            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string labels = await owner.GetStringAsync("/Owner/Labels?date=2099-01-01");
        labels.Should().Contain($"id=\"order-{first}\"").And.Contain($"id=\"order-{sharedComputer}\"", "someone else on the same computer has their own")
            .And.NotContain($"id=\"order-{second}\"").And.NotContain($"id=\"order-{refunded}\"");
        foreach (string list in new[] { "pickupDate=2099-01-01", "tab=all", $"tab=all&q={second}" })
        {
            string rows = System.Net.WebUtility.HtmlDecode(await owner.GetStringAsync("/Owner/Orders?" + list));
            rows.Should().Contain($">#{first} + #{second}<", "both payments are one row").And.Contain("8 ×").And
                .Contain($"refund-reason-{first}").And.Contain($"refund-reason-{second}", "each payment is refunded on its own");
        }

        HttpClient customer = factory.CreateBrowser();
        string pass = System.Net.WebUtility.HtmlDecode(await customer.GetStringAsync($"/Orders/Confirmation/{second}?key=key{second}"));
        pass.Should().Contain($"Order #{first}").And.Contain("8 × Adding roll", "both orders are on one pass").And.NotContain("9 ×").And.NotContain("Olly");
        string old = await customer.GetStringAsync($"/Orders/Confirmation/{refunded}?key=key{refunded}");
        old.Should().Contain($"Order #{refunded}").And.Contain("was refunded");

        string found = System.Net.WebUtility.HtmlDecode(await owner.GetStringAsync("/Owner/VerifyOrder?date=2099-01-01&code=adding+ada"));
        found.Should().Contain("8 × Adding roll").And.NotContain("Which one?");
        await factory.WithDbAsync(async db =>
        {
            var progress = new AirbaseBakery.Core.Services.OrderProgress(db, new AirbaseBakery.Core.Services.StoreCalendar(db, TimeProvider.System), TimeProvider.System);
            (await progress.SetAsync(second, FulfillmentStatuses.Collected)).Should().Be(2);
            db.ChangeTracker.Clear();
            (await db.Orders.SingleAsync(o => o.Id == first)).FulfillmentStatus.Should().Be(FulfillmentStatuses.Collected);
            (await db.Orders.SingleAsync(o => o.Id == sharedComputer)).FulfillmentStatus.Should().Be(FulfillmentStatuses.Pending);
        });

        Order For(string name, string email, int quantity, string? note) => new()
        {
            CustomerId = Order.GuestPrefix + "0123", GuestName = name, GuestEmail = email, CustomerNotes = note, PickupDate = date, PaymentStatus = PaymentStatuses.Paid,
            Items = [new OrderItem { ProductName = "Adding roll", Quantity = quantity, UnitPriceCents = 425 }]
        };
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
    public async Task ANoteOnADoughIsOnlyForTheBakeItWasWrittenOn()
    {
        using StoreFactory factory = await WithOrderAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        int other = await factory.SeedProductAsync("Smore", 500);
        await owner.PostFormAsync($"/Owner/BakeRecipe/{other}", new() { ["Input.PartIds"] = "1" });

        await owner.PostFormAsync("/Owner/BakeRecipe/1", new() { ["Input.PartIds"] = "1", ["Input.PartNotes[1]"] = " Roll it thinner " });

        (await owner.GetStringAsync(Kitchen)).Should().Contain("For Classic Roll</strong>").And.Contain("Roll it thinner</span>").And.Contain("Use warm milk", "the dough keeps its own notes");
        (await owner.GetStringAsync(Planner)).Should().Contain("Classic Roll:</strong> Roll it thinner", "she may bake from the printed list");
        (await owner.GetStringAsync("/Owner/Kitchen?bake=1")).Should().Contain("Roll it thinner");
        (await owner.GetStringAsync($"/Owner/Kitchen?bake={other}")).Should().NotContain("Roll it thinner");
        (await owner.GetStringAsync("/Owner/ProductEdit/1")).Should().Contain("value=\"Roll it thinner\"");
        (await owner.GetStringAsync("/Owner/Cookbook")).Should().Contain("Roll it thinner");
        (await factory.CreateBrowser().GetStringAsync("/Catalog")).Should().NotContain("Roll it thinner");

        using HttpResponseMessage tooLong = await owner.PostFormAsync("/Owner/BakeRecipe/1",
            new() { ["Input.PartIds"] = "1", ["Input.PartNotes[1]"] = new string('a', ProductRecipePart.NoteLimit + 1) });
        (await tooLong.Content.ReadAsStringAsync()).Should().Contain("up to 200 characters");
        await owner.PostFormAsync("/Owner/BakeRecipe/1", new() { ["Input.PartNotes[1]"] = "Roll it thinner" });
        (await factory.QueryDbAsync(db => db.Set<ProductRecipePart>().Select(l => l.ProductsId).ToListAsync())).Should().Equal([other], "the dough was removed from the other bake");
    }

    [Test]
    public async Task ANewDoughCanComeWithANoteForItsBake()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.PostFormAsync("/Owner/ProductEdit", new()
        {
            ["Input.Name"] = "Smore", ["Input.Price"] = "5.00", ["Input.MinimumQuantity"] = "1",
            ["Input.NewParts[0].Kind"] = "Dough", ["Input.NewParts[0].Name"] = "Soft dough", ["Input.NewParts[0].Note"] = "Chill it first"
        });

        ProductRecipePart link = await factory.QueryDbAsync(db => db.Set<ProductRecipePart>().Include(l => l.Part).Include(l => l.Bake).SingleAsync());
        (link.Bake.Name, link.Part.Name, link.Note).Should().Be(("Smore", "Soft dough", "Chill it first"));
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

    [Test]
    public async Task EachStepHasItsOwnBoxAndEmptyOnesAreLeftOut()
    {
        using StoreFactory factory = await WithOrderAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string token = await owner.TokenAsync("/Owner/BakeRecipe/1");
        Task<HttpResponseMessage> Save(params string[] steps) => owner.PostAsync("/Owner/BakeRecipe/1", new FormUrlEncodedContent(
            [new("__RequestVerificationToken", token), new("Input.PartIds", "1"), .. steps.Select(s => KeyValuePair.Create("Text.Steps", s))]));
        Task<string?> Saved() => factory.QueryDbAsync(db => db.Products.Select(p => p.RecipeSteps).FirstAsync());

        await Save("Roll it up", "", "Bake");
        (await Saved()).Should().Be("Roll it up\nBake");
        string page = await owner.GetStringAsync("/Owner/BakeRecipe/1");
        page.Should().Contain("Put it together", "it is made of a dough").And.Contain(">Roll it up</textarea>").And.Contain(">Bake</textarea>").And.NotContain("Customers never see");

        (await owner.GetStringAsync("/Owner/RecipePart/1")).Should().NotContain("Put it together", "a dough only has steps of its own");

        string tooLong = await (await Save(new string('a', 2500), new string('b', 2500))).Content.ReadAsStringAsync();
        tooLong.Should().Contain("Steps must be 4,000 characters or fewer.").And.Contain("bbb</textarea>", "what was typed is kept");
        (await Saved()).Should().Be("Roll it up\nBake");

        await Save("");
        (await Saved()).Should().BeNull();
    }
}
