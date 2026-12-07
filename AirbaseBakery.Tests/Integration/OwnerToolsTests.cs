using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Owner")]
public class OwnerToolsTests
{
    private static readonly string[] OwnerPages =
    [
        "/Owner", "/Owner/Orders", "/Owner/Products", "/Owner/ProductEdit", "/Owner/Calendar",
        "/Owner/Gallery", "/Owner/Financials", "/Owner/SiteContent"
    ];

    [Test]
    public async Task OwnerPagesRequireTheOwnerRole()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        foreach (string page in OwnerPages)
        {
            (await client.GetAsync(page)).Location().Should().Contain("/Identity/Account/Login", page);
            (await client.PostAsync(page, new FormUrlEncodedContent([]))).StatusCode.Should()
                .BeOneOf(HttpStatusCode.Redirect, HttpStatusCode.BadRequest);
        }

        await client.RegisterAsync("customer@example.com");
        foreach (string page in OwnerPages)
        {
            (await client.GetAsync(page)).Location().Should().Contain("AccessDenied", page);
        }

        HttpResponseMessage deniedPost = await client.PostFormAsync(
            "/Catalog",
            new Dictionary<string, string> { ["NoticeDays"] = "0" },
            "/Owner/Calendar?handler=Notice");
        deniedPost.Location().Should().Contain("AccessDenied");
    }

    [Test]
    public async Task SeededOwnerCanSignInAndSeeEveryTool()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        foreach (string page in OwnerPages)
        {
            (await client.GetAsync(page)).StatusCode.Should().Be(HttpStatusCode.OK, page);
        }

        (await client.GetStringAsync("/Owner")).Should().Contain("Getting started");
    }

    [Test]
    public async Task OwnerPublishesSiteCopyAndManagesTestimonials()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        const string editor = "/Owner/SiteContent";
        (await client.GetStringAsync("/About")).Should().Contain("Welcome to Airbase Bakery").And.Contain("Psalm 34:8");

        var copy = new Dictionary<string, string>
        {
            ["Copy.HomeAboutHeading"] = "About our kitchen",
            ["Copy.HomeAboutBody"] = "I bake every batch by hand.",
            ["Copy.AboutHeading"] = "Meet the baker",
            ["Copy.AboutIntro"] = "A little about my kitchen.",
            ["Copy.AboutBody"] = "My updated story.",
            ["Copy.AboutVerse"] = "Let all that you do be done in love.",
            ["Copy.AboutVerseReference"] = "1 Corinthians 16:14",
            ["Copy.FooterAbout"] = "A neighborhood bakery.",
            ["Copy.FooterVerse"] = "",
            ["Copy.FooterVerseReference"] = ""
        };
        (await client.PostFormAsync(editor, copy, editor + "?handler=Copy")).Location().Should().Be(editor);
        (await client.GetStringAsync("/")).Should().Contain("About our kitchen").And.Contain("I bake every batch by hand.");
        (await client.GetStringAsync("/About")).Should().Contain("Meet the baker").And.Contain("My updated story.")
            .And.Contain("1 Corinthians 16:14");
        (await client.GetStringAsync("/Catalog")).Should().Contain("A neighborhood bakery.").And.NotContain("Psalm 34:8");

        var quote = new Dictionary<string, string> { ["input.Quote"] = "Delicious <rolls>!", ["input.Attribution"] = "Sam" };
        (await client.PostFormAsync(editor, quote, editor + "?handler=Testimonial")).Location().Should().Contain("#testimonials");
        (await client.GetStringAsync("/")).Should().Contain("Delicious &lt;rolls&gt;!").And.Contain("Sam");
        int id = await factory.QueryDbAsync(db => db.Testimonials.Select(t => t.Id).SingleAsync());
        quote["input.Quote"] = "Even better warm.";
        await client.PostFormAsync(editor, quote, editor + $"?handler=Testimonial&id={id}");
        (await client.GetStringAsync("/")).Should().Contain("Even better warm.").And.NotContain("Delicious");
        await client.PostFormAsync(editor, new Dictionary<string, string>(), editor + $"?handler=DeleteTestimonial&id={id}");
        (await client.GetStringAsync("/")).Should().NotContain("What customers say");
    }

    [Test]
    public async Task OwnerAddsHidesAndDeletesBakesAndRejectsInvalidPrices()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();

        HttpResponseMessage added = await client.PostMultipartAsync(
            "/Owner/ProductEdit",
            new Dictionary<string, string>
            {
                ["Input.Name"] = "Fresh roll", 
                ["Input.Description"] = "Tasty", 
                ["Input.Price"] = "5.50",
                ["Input.IsAvailable"] = "true"
            },
            ("Input.NewMedia", await TestIcons.PngAsync(), "roll.png"));
        added.Location().Should().Be("/Owner/Products");
        Product product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.PriceCents.Should().Be(550);
        product.ImagePath.Should().NotBeNull();
        (await client.GetStringAsync("/Catalog")).Should().Contain("Fresh roll").And.Contain("$5.50");

        HttpResponseMessage invalid = await client.PostMultipartAsync(
            $"/Owner/ProductEdit/{product.Id}",
            new Dictionary<string, string>
                { ["Input.Id"] = product.Id.ToString(), ["Input.Name"] = "Fresh roll", ["Input.Price"] = "0" },
            null);
        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        (await invalid.Content.ReadAsStringAsync()).Should().Contain("Enter a price between");

        await client.PostFormAsync(
            "/Owner/Products",
            new Dictionary<string, string>(),
            $"/Owner/Products?handler=Toggle&id={product.Id}");
        (await client.GetStringAsync("/Owner/Products")).Should().Contain("is now hidden from the shop");
        (await client.GetStringAsync("/Catalog")).Should().NotContain("Fresh roll");

        await client.PostFormAsync(
            "/Owner/Products",
            new Dictionary<string, string>(),
            $"/Owner/Products?handler=Delete&id={product.Id}");
        (await factory.QueryDbAsync(db => db.Products.CountAsync())).Should().Be(0);
        Directory.GetFiles(factory.ImageDirectory).Should().BeEmpty("the deleted bake's photo is removed too");
    }

    [Test]
    public async Task OwnerCanScheduleValidateAndDisableSale()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        var fields = new Dictionary<string, string>
        {
            ["Input.Name"] = "Sale roll", ["Input.Price"] = "5.00", ["Input.MinimumQuantity"] = "1",
            ["Input.IsAvailable"] = "true", ["Input.SaleEnabled"] = "true", ["Input.SalePrice"] = "3.50",
            ["Input.SaleStartDate"] = "2030-06-02", ["Input.SaleEndDate"] = "2030-06-05"
        };
        (await client.PostFormAsync("/Owner/ProductEdit", fields, "/Owner/ProductEdit")).Location()
            .Should().Be("/Owner/Products");
        Product product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.SalePriceCents.Should().Be(350);
        product.SaleStartDate.Should().Be(new DateOnly(2030, 6, 2));
        product.SaleEndDate.Should().Be(new DateOnly(2030, 6, 5));
        string editor = $"/Owner/ProductEdit/{product.Id}";
        (await client.GetStringAsync(editor)).Should().Contain("2030-06-02").And.Contain("2030-06-05");
        fields["Input.Id"] = product.Id.ToString();
        fields["Input.SalePrice"] = "5.00";
        fields["Input.SaleEndDate"] = "2030-06-01";
        HttpResponseMessage invalid = await client.PostFormAsync(editor, fields, editor);
        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        (await invalid.Content.ReadAsStringAsync()).Should().Contain("below the regular price")
            .And.Contain("on or after the start date");
        (await factory.QueryDbAsync(db => db.Products.SingleAsync())).SalePriceCents.Should().Be(350);
        fields["Input.SaleEnabled"] = "false";
        (await client.PostFormAsync(editor, fields, editor)).Location().Should().Be("/Owner/Products");
        product = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        product.SalePriceCents.Should().BeNull();
        product.SaleStartDate.Should().BeNull();
        product.SaleEndDate.Should().BeNull();
    }

    [Test]
    public async Task OwnerOrdersBakesAndCanSelectOnlyThreeFavorites()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        await factory.WithDbAsync(async db =>
        {
            db.Products.AddRange(
                new[] { "Alpha bun", "Bravo bun", "Charlie bun", "Delta bun" }.Select(name =>
                    new Product { Name = name, PriceCents = 450, IsAvailable = true }));
            await db.SaveChangesAsync();
        });
        List<Product> products = await factory.QueryDbAsync(db => db.Products.OrderBy(p => p.Name).ToListAsync());
        var ranks = products.AsEnumerable()
            .Reverse()
            .Select((p, i) => (p.Id, Index: i))
            .ToDictionary(p => $"bakeIds[{p.Index}]", p => p.Id.ToString());
        (await client.PostFormAsync("/Owner/Products", ranks, "/Owner/Products?handler=Reorder")).Location()
            .Should()
            .Be("/Owner/Products");

        foreach (Product product in products)
        {
            await client.PostFormAsync(
                "/Owner/Products",
                new Dictionary<string, string>(),
                $"/Owner/Products?handler=Favorite&id={product.Id}");
        }

        (await factory.QueryDbAsync(db => db.Products.CountAsync(p => p.IsFavorite))).Should().Be(3);
        Product delta = products[3];
        string editor = $"/Owner/ProductEdit/{delta.Id}";
        await client.PostFormAsync(
            editor,
            new Dictionary<string, string>
            {
                ["Input.Id"] = delta.Id.ToString(), ["Input.Name"] = delta.Name, ["Input.Price"] = "4.50",
                ["Input.MinimumQuantity"] = "1", ["Input.IsAvailable"] = "true", ["Input.IsFavorite"] = "true"
            },
            editor);
        (await factory.QueryDbAsync(db => db.Products.SingleAsync(p => p.Id == delta.Id))).IsFavorite.Should()
            .BeFalse();

        string catalog = await client.GetStringAsync("/Catalog");
        catalog.Should().Contain("Delta bun").And.Contain("Alpha bun");
        catalog.IndexOf("Delta bun", StringComparison.Ordinal)
            .Should()
            .BeLessThan(catalog.IndexOf("Alpha bun", StringComparison.Ordinal));
        string home = await client.GetStringAsync("/");
        home.Should().Contain("Charlie bun").And.Contain("Alpha bun").And.NotContain("Delta bun");
        home.IndexOf("Charlie bun", StringComparison.Ordinal)
            .Should()
            .BeLessThan(home.IndexOf("Alpha bun", StringComparison.Ordinal));
    }

    [Test]
    public async Task OwnerSetsNoticeAndBlocksAndReopensDateRanges()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        (await client.PostFormAsync(
                "/Owner/Calendar",
                new Dictionary<string, string> { ["NoticeDays"] = "7" },
                "/Owner/Calendar?handler=Notice")).StatusCode.Should()
            .Be(HttpStatusCode.Redirect);
        (await client.GetStringAsync("/Catalog")).Should().Contain("at least 7 days");

        await client.PostFormAsync(
            "/Owner/Calendar",
            new Dictionary<string, string> { ["From"] = "2099-01-02", ["To"] = "2099-01-04" },
            "/Owner/Calendar?handler=Block");
        await client.PostFormAsync(
            "/Owner/Calendar",
            new Dictionary<string, string> { ["From"] = "2099-01-03" },
            "/Owner/Calendar?handler=Block");
        List<BlockedDate> blocked =
            await factory.QueryDbAsync(db => db.BlockedDates.OrderBy(d => d.Date).ToListAsync());
        blocked.Select(d => d.Date)
            .Should()
            .Equal(new DateOnly(2099, 1, 2), new DateOnly(2099, 1, 3), new DateOnly(2099, 1, 4));

        await client.PostFormAsync(
            "/Owner/Calendar",
            new Dictionary<string, string>(),
            $"/Owner/Calendar?handler=Reopen&id={blocked[0].Id}");
        (await factory.QueryDbAsync(db => db.BlockedDates.CountAsync())).Should().Be(2);

        HttpResponseMessage invalid = await client.PostFormAsync(
            "/Owner/Calendar",
            new Dictionary<string, string> { ["NoticeDays"] = "-1" },
            "/Owner/Calendar?handler=Notice");
        invalid.StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.QueryDbAsync(db => db.StoreSettings.SingleAsync())).MinimumNoticeDays.Should().Be(7);
    }

    [Test]
    public async Task OwnerMovesPaidOrdersThroughFulfillment()
    {
        using var factory = new StoreFactory();
        int orderId = 0;
        await factory.WithDbAsync(async db =>
        {
            var order = new Order
            {
                CustomerId = "x", PaymentStatus = PaymentStatuses.Paid, PickupDate = new DateOnly(2099, 1, 1),
                Items = [new OrderItem { ProductName = "Roll", Quantity = 2, UnitPriceCents = 425 }]
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        });
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        (await client.GetStringAsync("/Owner/Orders")).Should()
            .Contain($"Order #{orderId}")
            .And.Contain("$8.50")
            .And.Contain("Mark ready for pickup");

        await client.PostFormAsync(
            "/Owner/Orders",
            new Dictionary<string, string>(),
            $"/Owner/Orders?handler=Status&id={orderId}&status=Ready");
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync())).FulfillmentStatus.Should()
            .Be(FulfillmentStatuses.Ready);
        await client.PostFormAsync(
            "/Owner/Orders",
            new Dictionary<string, string>(),
            $"/Owner/Orders?handler=Status&id={orderId}&status=Collected");
        (await client.GetStringAsync("/Owner/Orders")).Should().Contain("Nothing to prepare");

        const string pickupPage = "/Owner/Orders?pickupDate=2099-01-01";
        int itemId = await factory.QueryDbAsync(db => db.OrderItems.Select(i => i.Id).SingleAsync());
        HttpResponseMessage costSaved = await client.PostFormAsync(
            pickupPage,
            new Dictionary<string, string> { ["unitCost"] = "1.25" },
            $"/Owner/Orders?handler=OrderCost&itemId={itemId}&pickupDate=2099-01-01");
        costSaved.Location().Should().Be(pickupPage);
        (await factory.QueryDbAsync(db => db.OrderItems.SingleAsync())).UnitCostCents.Should().Be(125);
        (await client.GetStringAsync("/Owner/Financials")).Should().Contain("$6.00");

        (await client.GetStringAsync("/Owner/Calendar?handler=Events&start=2099-01-01&end=2099-02-01")).Should()
            .Contain(pickupPage);
        (await client.GetStringAsync(pickupPage)).Should().Contain($"Order #{orderId}").And.Contain("Undo collected");
        (await client.GetStringAsync("/Owner/Orders?pickupDate=2099-01-02")).Should()
            .Contain("No paid pickups on this day.");
        HttpResponseMessage restored = await client.PostFormAsync(
            pickupPage,
            new Dictionary<string, string>(),
            $"/Owner/Orders?handler=Status&id={orderId}&status=Pending&pickupDate=2099-01-01");
        restored.Headers.Location?.OriginalString.Should().Be(pickupPage);

        (await client.PostFormAsync(
                "/Owner/Orders",
                new Dictionary<string, string>(),
                $"/Owner/Orders?handler=Status&id={orderId}&status=Bogus")).StatusCode.Should()
            .Be(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task OwnerReviewsAndHandlesCustomRequests()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(
                new CustomRequest { Name = "Guest", Email = "guest@example.com", Description = "<cake>" });
            await db.SaveChangesAsync();
        });
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        (await client.GetStringAsync("/Owner/Orders?tab=requests")).Should()
            .Contain("guest@example.com")
            .And.Contain("&lt;cake&gt;");
        int id = await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.Id).SingleAsync());
        await client.PostFormAsync(
            "/Owner/Orders?tab=requests",
            new Dictionary<string, string>(),
            $"/Owner/Orders?handler=HandleRequest&id={id}&handled=true");
        (await client.GetStringAsync("/Owner/Orders?tab=requests")).Should().Contain("all caught up");
        (await client.GetStringAsync("/Owner/Orders?tab=handled")).Should().Contain("guest@example.com");
        (await client.GetStringAsync("/Owner/Orders")).Should()
            .NotContain("guest@example.com", "requests have their own tab");
    }

    [Test]
    public async Task OwnerManagesTheAboutPageSlideshow()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        byte[] png = await TestIcons.PngAsync();

        async Task<HttpResponseMessage> PostAsync(
            string path,
            IEnumerable<(string Key, string Value)> fields,
            int files)
        {
            var content = new MultipartFormDataContent
                { { new StringContent(await client.TokenAsync("/Owner/Gallery")), "__RequestVerificationToken" } };
            foreach ((string key, string value) in fields)
            {
                content.Add(new StringContent(value), key);
            }

            for (int i = 0; i < files; i++) content.Add(new ByteArrayContent(png), "Input.NewMedia", $"tray{i}.png");

            return await client.PostAsync(path, content);
        }

        // "Add files": two New tiles, nothing on the About page yet.
        HttpResponseMessage uploaded = await PostAsync(
            UploadAction(await client.GetStringAsync("/Owner/Gallery")),
            [],
            2);
        uploaded.StatusCode.Should().Be(HttpStatusCode.OK);
        string html = await uploaded.Content.ReadAsStringAsync();
        string[] pending = System.Text.RegularExpressions.Regex.Matches(
                html,
                "name=\"Input.MediaOrder\" value=\"([a-f0-9]{32}\\.png)\"")
            .Select(m => m.Groups[1].Value)
            .ToArray();
        pending.Should().HaveCount(2);
        (await factory.CreateBrowser().GetStringAsync("/About")).Should().NotContain("Fresh bakes gallery");

        // Save in swapped order with descriptions; a blank description falls back to the default.
        (await PostAsync(
                SaveAction(html),
                [
                    ("Input.MediaOrder", pending[1]), ("Input.MediaOrder", pending[0]),
                    ("Input.Details[0].Key", pending[1]), ("Input.Details[0].Value.AltText", "Second tray"),
                    ("Input.Details[0].Value.Caption", "Second tray caption"),
                    ("Input.Details[1].Key", pending[0]), ("Input.Details[1].Value.AltText", string.Empty)
                ],
                0)).Location()
            .Should()
            .Be("/Owner/Gallery");

        string about = await factory.CreateBrowser().GetStringAsync("/About");
        about.Should()
            .Contain("Fresh bakes gallery")
            .And.Contain("alt=\"Second tray\"")
            .And.Contain("Pause slideshow")
            .And.Contain($"alt=\"{UI.Pages.Owner.GalleryModel.DefaultAltText}\"");
        about.IndexOf("Second tray", StringComparison.Ordinal)
            .Should()
            .BeLessThan(about.IndexOf(UI.Pages.Owner.GalleryModel.DefaultAltText, StringComparison.Ordinal));

        // Tick Remove on the second one and save: gone from the slideshow and from storage.
        List<GalleryImage> slides =
            await factory.QueryDbAsync(db => db.GalleryImages.OrderBy(g => g.SortOrder).ToListAsync());
        (await factory.CreateBrowser().GetAsync("/media/" + slides[1].ImagePath)).StatusCode.Should()
            .Be(HttpStatusCode.OK);
        (await PostAsync(
                "/Owner/Gallery",
                [
                    ("Input.MediaOrder", slides[0].Id.ToString()), ("Input.MediaOrder", slides[1].Id.ToString()),
                    ("Input.RemoveMedia", slides[1].Id.ToString())
                ],
                0)).Location()
            .Should()
            .Be("/Owner/Gallery");
        (await factory.QueryDbAsync(db => db.GalleryImages.CountAsync())).Should().Be(1);
        (await factory.CreateBrowser().GetAsync("/media/" + slides[1].ImagePath)).StatusCode.Should()
            .Be(HttpStatusCode.NotFound);
        (await factory.QueryDbAsync(db => db.GalleryImages.SingleAsync())).AltText.Should()
            .Be("Second tray", "saving without details keeps the existing description");
    }

    [Test]
    public async Task AddFilesShowsPhotosToArrangeBeforeSaving()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        byte[] png = await TestIcons.PngAsync();

        async Task<HttpResponseMessage> PostAsync(
            string path,
            IEnumerable<(string Key, string Value)> fields,
            int files)
        {
            var content = new MultipartFormDataContent
                { { new StringContent(await client.TokenAsync("/Owner/ProductEdit")), "__RequestVerificationToken" } };
            foreach ((string key, string value) in fields)
            {
                content.Add(new StringContent(value), key);
            }

            for (int i = 0; i < files; i++) content.Add(new ByteArrayContent(png), "Input.NewMedia", $"roll{i}.png");

            return await client.PostAsync(path, content);
        }

        // "Add files" with the rest of the form still empty: no validation complaints, two pending tiles.
        HttpResponseMessage uploaded = await PostAsync(
            UploadAction(await client.GetStringAsync("/Owner/ProductEdit")),
            [],
            2);
        uploaded.StatusCode.Should().Be(HttpStatusCode.OK);
        string html = await uploaded.Content.ReadAsStringAsync();
        html.Should().NotContain(">Give your bake a name.<", "nothing but the files is checked");
        string[] pending = System.Text.RegularExpressions.Regex
            .Matches(html, "name=\"Input.MediaOrder\" value=\"([a-f0-9]{32}\\.png)\"")
            .Select(m => m.Groups[1].Value)
            .ToArray();
        pending.Should().HaveCount(2);
        (await client.GetAsync("/media/" + pending[0])).StatusCode.Should()
            .Be(HttpStatusCode.OK, "the owner can preview it");

        // Save with the order swapped.
        HttpResponseMessage saved = await PostAsync(
            SaveAction(html),
            [
                ("Input.Name", "Arranged roll"), ("Input.Price", "4"), ("Input.MinimumQuantity", "1"),
                ("Input.IsAvailable", "true"), ("Input.MediaOrder", pending[1]), ("Input.MediaOrder", pending[0])
            ],
            0);
        saved.StatusCode.Should().Be(HttpStatusCode.Redirect);
        Product product = await factory.QueryDbAsync(db => db.Products.Include(p => p.Images).SingleAsync());
        product.Images.OrderBy(i => i.SortOrder).Select(i => i.ImagePath).Should().Equal(pending[1], pending[0]);
        product.ImagePath.Should().Be(pending[1]);

        // Add one more, tick Remove on it, save: it's gone from the bake and from storage.
        string editPath = "/Owner/ProductEdit/" + product.Id;
        HttpResponseMessage again = await PostAsync(
            UploadAction(await client.GetStringAsync(editPath)),
            [("Input.Id", product.Id.ToString())],
            1);
        string extra = System.Text.RegularExpressions.Regex.Matches(
                await again.Content.ReadAsStringAsync(),
                "name=\"Input.MediaOrder\" value=\"([a-f0-9]{32}\\.png)\"")
            .Select(m => m.Groups[1].Value)
            .Except(pending)
            .Single();
        (await PostAsync(
                editPath,
                [
                    ("Input.Id", product.Id.ToString()), ("Input.Name", "Arranged roll"), ("Input.Price", "4"),
                    ("Input.MinimumQuantity", "1"), ("Input.IsAvailable", "true"), ("Input.MediaOrder", pending[1]),
                    ("Input.MediaOrder", pending[0]), ("Input.MediaOrder", extra), ("Input.RemoveMedia", extra)
                ],
                0)).StatusCode.Should()
            .Be(HttpStatusCode.Redirect);
        product = await factory.QueryDbAsync(db => db.Products.Include(p => p.Images).SingleAsync());
        product.Images.Select(i => i.ImagePath).Should().NotContain(extra);
        (await client.GetAsync("/media/" + extra)).StatusCode.Should()
            .Be(HttpStatusCode.NotFound, "the file was deleted");
        (await client.GetStringAsync(editPath)).Should().NotContain(extra);
    }

    [Test]
    public async Task RecordedPaymentsCountInFinancialsAndDashboardSales()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();
        string today = DateTime.UtcNow.AddDays(-1)
            .ToString("yyyy-MM-dd"); // yesterday: never "in the future" in any time zone

        int rollId = 0;
        await factory.WithDbAsync(async db =>
        {
            var roll = new Product
                { Name = "Maple pecan roll", PriceCents = 450, UnitCostCents = 100, IsAvailable = true };
            db.Products.Add(roll);
            await db.SaveChangesAsync();
            rollId = roll.Id;
        });
        (await client.GetStringAsync("/Owner")).Should()
            .NotContain("Record a payment")
            .And.NotContain("Upcoming pickups");
        (await client.GetStringAsync("/Owner/Orders?tab=payments")).Should().Contain(">Maple pecan roll</option>");

        HttpResponseMessage added = await client.PostFormAsync(
            "/Owner/Orders?tab=payments",
            new Dictionary<string, string>
            {
                ["Input.Amount"] = "36.50", ["Input.Date"] = today, ["Input.ProductId"] = rollId.ToString(),
                ["Input.Quantity"] = "8",
                ["Input.Customer"] = "Sarah", ["Input.Note"] = "Baby shower rolls"
            },
            "/Owner/Orders?handler=AddPayment");
        added.Location().Should().Be("/Owner/Orders?tab=payments");

        (await client.GetStringAsync("/Owner")).Should().Contain("$36.50");
        ManualPayment payment = await factory.QueryDbAsync(db => db.ManualPayments.SingleAsync());
        payment.UnitCostCents.Should().Be(100);
        (await client.GetStringAsync("/Owner/Financials")).Should().Contain("Maple pecan roll").And.Contain("$28.50");

        await client.PostFormAsync(
            "/Owner/Orders?tab=payments",
            new Dictionary<string, string> { ["unitCost"] = "1.50" },
            $"/Owner/Orders?handler=PaymentCost&id={payment.Id}");
        (await factory.QueryDbAsync(db => db.ManualPayments.SingleAsync())).UnitCostCents.Should().Be(150);

        await client.PostFormAsync(
            "/Owner/Financials",
            new Dictionary<string, string>
            {
                ["Input.Date"] = today, ["Input.Description"] = "Packaging", ["Input.Amount"] = "3.00"
            },
            "/Owner/Financials?handler=AddPurchase");
        await client.PostFormAsync(
            "/Owner/Financials",
            new Dictionary<string, string>
            {
                ["Input.Date"] = today, ["Input.Description"] = "Flour", ["Input.Amount"] = "5.00",
                ["Input.IncludedInBakeCosts"] = "true"
            },
            "/Owner/Financials?handler=AddPurchase");
        (await client.GetStringAsync("/Owner/Financials")).Should()
            .Contain("Packaging")
            .And.Contain("Flour")
            .And.Contain("$21.50");
        (await client.GetStringAsync("/Owner/Orders?tab=payments")).Should()
            .Contain("Baby shower rolls")
            .And.Contain("8 × Maple pecan roll");

        HttpResponseMessage rejected = await client.PostFormAsync(
            "/Owner/Orders?tab=payments",
            new Dictionary<string, string>
            {
                ["Input.Amount"] = "5", ["Input.Date"] = today, ["Input.ProductId"] = string.Empty,
                ["Input.Quantity"] = "1"
            },
            "/Owner/Orders?handler=AddPayment");
        rejected.StatusCode.Should().Be(HttpStatusCode.OK, "a custom order needs a note");
        (await factory.QueryDbAsync(db => db.ManualPayments.CountAsync())).Should().Be(1);
    }

    private static string UploadAction(string html)
    {
        Match action = System.Text.RegularExpressions.Regex.Match(
            html,
            """<button\b(?=[^>]*data-upload-button)[^>]*\bformaction="([^"]+)"[^>]*>""");
        action.Success.Should().BeTrue("Add files must submit to the upload handler");
        return WebUtility.HtmlDecode(action.Groups[1].Value);
    }

    private static string SaveAction(string html)
    {
        Match action = System.Text.RegularExpressions.Regex.Match(
            html,
            """<form\b(?=[^>]*enctype="multipart/form-data")[^>]*\baction="([^"]+)"[^>]*>""");
        action.Success.Should().BeTrue("the editor must specify where to save after Add files");
        return WebUtility.HtmlDecode(action.Groups[1].Value);
    }
}