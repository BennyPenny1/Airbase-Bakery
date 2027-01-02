using System.Net;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("PickupDrops")]
public class PickupDropsEmailsAndContactTests
{
    [Test]
    public async Task OwnerSchedulesPickupDateWithStockLimitAndSaleAndCustomerSeesItOnCatalog()
    {
        var fakeEmail = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: fakeEmail);
        int classicId = await factory.SeedProductAsync("Classic Cinnamon Roll", 500, isAvailable: true);
        int mapleId = await factory.SeedProductAsync("Maple Pecan Roll", 600, isAvailable: true);

        // Customer registers and opts into pickup date notifications
        HttpClient customer = factory.CreateBrowser();
        using HttpResponseMessage reg = await customer.PostFormAsync(
            "/Identity/Account/Register",
            new Dictionary<string, string>
            {
                ["Input.FullName"] = "Fan Customer",
                ["Input.Email"] = "fan@example.com",
                ["Input.Password"] = StoreFactory.CustomerPassword,
                ["Input.ConfirmPassword"] = StoreFactory.CustomerPassword,
                ["Input.NotifyNewPickupDates"] = "true"
            });
        reg.StatusCode.Should().Be(HttpStatusCode.Redirect);
        await factory.ConfirmEmailAsync("fan@example.com");
        (await factory.QueryDbAsync(db => db.PickupSubscribers.SingleAsync())).Email.Should().Be("fan@example.com");

        // Owner runs the 3-step pickup date wizard: schedules a future date with Classic on sale ($4.00, stock 10, max 4) and emails subscribers
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        DateOnly dropDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        using HttpResponseMessage wizardPost = await owner.PostFormAsync(
            "/Owner/PickupDateWizard",
            new Dictionary<string, string>
            {
                ["Input.Date"] = dropDate.ToString("yyyy-MM-dd"),
                ["Input.Title"] = "Saturday Morning Bake",
                ["Input.StartTime"] = "09:00",
                ["Input.EndTime"] = "12:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
                ["Input.IsPublished"] = "true",
                ["Input.Products[0].ProductId"] = classicId.ToString(),
                ["Input.Products[0].Selected"] = "true",
                ["Input.Products[0].StockLimit"] = "10",
                ["Input.Products[0].MaxPerOrder"] = "4",
                ["Input.Products[0].OnSale"] = "true",
                ["Input.Products[0].SalePrice"] = "4.00",
                ["Input.Products[1].ProductId"] = mapleId.ToString(),
                ["Input.Products[1].Selected"] = "false",
                ["Input.SendAnnouncement"] = "true",
                ["Input.Words.Subject"] = "Saturday rolls are live!",
                ["Input.Words.Headline"] = "Fresh Saturday Bake",
                ["Input.Words.Body"] = "Warm cinnamon rolls ready for Saturday morning pickup.",
                ["Input.EmailIncludeMenu"] = "true",
                ["Input.EmailIncludePickupInfo"] = "true"
            });
        wizardPost.StatusCode.Should().Be(HttpStatusCode.Redirect);

        // Announcement email sent to subscriber with menu, sale price, and unsubscribe link
        EmailMessage sent = fakeEmail.Sent.Should().ContainSingle().Subject;
        sent.To.Should().Be("fan@example.com");
        sent.Subject.Should().Be("Saturday rolls are live!");
        sent.Html.Should().Contain("Classic Cinnamon Roll").And.Contain("$4.00").And.Contain("/Unsubscribe?token=");

        // Storefront defaults to this next pickup date, shows Classic on sale with 10 left and limit 4, omits Maple
        string catalog = WebUtility.HtmlDecode(await customer.GetStringAsync("/Catalog"));
        catalog.Should()
            .Contain("Select your pickup date")
            .And.Contain("Saturday Morning Bake")
            .And.Contain("9:00 AM – 12:00 PM")
            .And.Contain("Classic Cinnamon Roll")
            .And.Contain("$4.00")
            .And.Contain("$5.00")
            .And.Contain("10 left")
            .And.Contain("Limit 4 per customer")
            .And.NotContain("Maple Pecan Roll");
    }

    [Test]
    public async Task ScheduledPickupEnforcesStockLimitAndPerOrderMaxAndDecrementsStockOnPaidOrders()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500);
        DateOnly dropDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5);

        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(new PickupDay
            {
                Date = dropDate,
                Title = "Weekend Drop",
                IsPublished = true,
                CreatedAt = DateTimeOffset.UtcNow,
                Items =
                [
                    new PickupDayItem
                    {
                        ProductId = rollId,
                        StockLimit = 5,
                        MaxPerOrder = 4,
                        SalePriceCents = 375
                    }
                ]
            });
            await db.SaveChangesAsync();
        });

        using IServiceScope scope = factory.Services.CreateScope();
        PickupOrders orders = scope.ServiceProvider.GetRequiredService<PickupOrders>();

        // Exceeding MaxPerOrder (4) is rejected
        await FluentActions.Awaiting(() => orders.CreateAsync("cust1", dropDate, new Dictionary<int, int> { [rollId] = 5 }))
            .Should().ThrowAsync<ArgumentException>().WithMessage("*limited to 4*");

        // Valid order uses per-day sale price ($3.75)
        Order first = await orders.CreateAsync("cust1", dropDate, new Dictionary<int, int> { [rollId] = 3 });
        first.TotalCents.Should().Be(3 * 375);

        // Mark first order paid — remaining stock is now 2
        await factory.WithDbAsync(async db =>
        {
            Order tracked = await db.Orders.SingleAsync(o => o.Id == first.Id);
            tracked.PaymentStatus = PaymentStatuses.Paid;
            await db.SaveChangesAsync();
        });

        // Ordering 3 more exceeds remaining 2
        await FluentActions.Awaiting(() => orders.CreateAsync("cust2", dropDate, new Dictionary<int, int> { [rollId] = 3 }))
            .Should().ThrowAsync<ArgumentException>().WithMessage("*Only 2 rolls*");

        // Ordering remaining 2 succeeds
        Order second = await orders.CreateAsync("cust2", dropDate, new Dictionary<int, int> { [rollId] = 2 });
        second.TotalCents.Should().Be(2 * 375);
    }

    [Test]
    public async Task CustomerCanUnsubscribeViaTokenAndToggleInAccountSettings()
    {
        using var factory = new StoreFactory();
        HttpClient customer = factory.CreateBrowser();
        await customer.PostFormAsync(
            "/Identity/Account/Register",
            new Dictionary<string, string>
            {
                ["Input.FullName"] = "Alerts Customer",
                ["Input.Email"] = "alerts@example.com",
                ["Input.Password"] = StoreFactory.CustomerPassword,
                ["Input.ConfirmPassword"] = StoreFactory.CustomerPassword,
                ["Input.NotifyNewPickupDates"] = "true"
            });

        await factory.ConfirmEmailAsync("alerts@example.com");
        PickupSubscriber sub = await factory.QueryDbAsync(db => db.PickupSubscribers.SingleAsync());
        sub.IsSubscribed.Should().BeTrue();

        string link = $"/Unsubscribe?token={sub.UnsubscribeToken}";
        (await customer.GetStringAsync(link)).Should().Contain("Stop getting my emails?");
        (await factory.QueryDbAsync(db => db.PickupSubscribers.SingleAsync())).IsSubscribed.Should().BeTrue("mail programs open links to check them");

        using HttpResponseMessage pressed = await customer.PostFormAsync(link, new Dictionary<string, string> { ["Token"] = sub.UnsubscribeToken });
        (await pressed.Content.ReadAsStringAsync()).Should().Contain("You've been unsubscribed");

        (await factory.QueryDbAsync(db => db.PickupSubscribers.SingleAsync())).IsSubscribed.Should().BeFalse();

        // Re-subscribe from Account -> Manage -> Notifications
        using HttpResponseMessage resub = await customer.PostFormAsync(
            "/Identity/Account/Manage/Notifications",
            new Dictionary<string, string> { ["NotifyNewPickupDates"] = "true" });
        resub.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.PickupSubscribers.SingleAsync())).IsSubscribed.Should().BeTrue();
    }

    [Test]
    public async Task ContactPagePersistsMessageEmailsOwnerAndAppearsInOwnerInbox()
    {
        var fakeEmail = new FakeEmail();
        using var factory = new StoreFactory(
            settings: new Dictionary<string, string?> { ["Email:Owner"] = "baker@example.com" },
            emailDelivery: fakeEmail);
        HttpClient guest = factory.CreateBrowser();

        string contactHtml = await guest.GetStringAsync("/Contact");
        contactHtml.Should().Contain("Get in touch").And.Contain("Direct ways to reach me");

        using HttpResponseMessage post = await guest.PostFormAsync(
            "/Contact",
            new Dictionary<string, string>
            {
                ["Input.Name"] = "Jamie",
                ["Input.Email"] = "jamie@example.com",
                ["Input.Topic"] = "Allergens & ingredients",
                ["Input.Message"] = "Do your classic rolls contain any tree nuts?"
            },
            "/Contact?handler=SendMessage");
        post.StatusCode.Should().Be(HttpStatusCode.Redirect);

        Conversation saved = await factory.QueryDbAsync(db => db.Conversations.SingleAsync());
        saved.Name.Should().Be("Jamie");
        saved.Topic.Should().Be("Allergens & ingredients");
        fakeEmail.Sent.Should().ContainSingle().Which.To.Should().Be("baker@example.com");

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string inboxHtml = await owner.GetStringAsync("/Owner/Messages");
        inboxHtml.Should().Contain("Jamie").And.Contain("Do your classic rolls contain any tree nuts?");
    }

    [Test]
    public async Task FinancialsProvidesCsvExportsCategoriesAndPermanentMonthlyPnl()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");

        await owner.PostFormAsync(
            "/Owner/Financials",
            new Dictionary<string, string>
            {
                ["Input.Date"] = yesterday,
                ["Input.Category"] = PurchaseCategories.Packaging,
                ["Input.Description"] = "Kraft bakery boxes",
                ["Input.Vendor"] = "Costco",
                ["Input.Amount"] = "24.00"
            },
            "/Owner/Financials?handler=AddPurchase");

        await owner.PostFormAsync(
            "/Owner/Financials",
            new Dictionary<string, string>
            {
                ["QuickPayment.Date"] = yesterday,
                ["QuickPayment.PaymentMethod"] = PaymentMethods.Venmo,
                ["QuickPayment.ProductId"] = rollId.ToString(),
                ["QuickPayment.Quantity"] = "12",
                ["QuickPayment.Amount"] = "60.00",
                ["QuickPayment.Customer"] = "Alex"
            },
            "/Owner/Financials?handler=AddQuickPayment");

        string finHtml = await owner.GetStringAsync("/Owner/Financials");
        finHtml.Should()
            .Contain("Kraft bakery boxes")
            .And.Contain("Costco")
            .And.Contain("$60.00")
            .And.Contain("$36.00")
            .And.Contain("id=\"finance-total\"")
            .And.Contain("sales reached $60.00 and you kept $36.00")
            .And.NotContain("id=\"finance-months\"", "one month has nothing to stand beside");

        string ledgerCsv = await owner.GetStringAsync("/Owner/Financials?handler=ExportLedgerCsv");
        ledgerCsv.Should().Contain("Kraft bakery boxes").And.Contain("Venmo").And.Contain("60.00");

        string pnlCsv = await owner.GetStringAsync("/Owner/Financials?handler=ExportMonthlyPnlCsv");
        pnlCsv.Should().Contain("CumulativeNetUSD").And.Contain("36.00");
    }

    [Test]
    public async Task CustomPickupDateRequestPageExplainsNonGuaranteedAvailability()
    {
        using var factory = new StoreFactory();
        HttpClient guest = await factory.CreateCustomerBrowserAsync();

        string html = await guest.GetStringAsync("/CustomRequest?reason=date");
        html.Should()
            .Contain("Request a private pickup")
            .And.Contain("Requested pickup date")
            .And.Contain("If I can make it work")
            .And.Contain("service fee");
    }

    [Test]
    public async Task ThemeColorsCanBePickedOrTyped()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string html = await owner.GetStringAsync("/Owner/Theme");

        foreach ((string field, string label, string color) in new[]
                 {
                     ("PrimaryColor", "Text color", SitePalette.Default.Primary),
                     ("SurfaceColor", "Background color", SitePalette.Default.Surface),
                     ("AccentColor", "Accent color", SitePalette.Default.Accent)
                 })
        {
            html.Should().MatchRegex($"data-color-picker data-label=\"{label}\">\\s*<button type=\"button\"[^>]*style=\"--picked: {color}\"");
            html.Should().MatchRegex($"<input type=\"text\"[^>]*name=\"Input\\.{field}\" value=\"{color}\"");
        }

        html.Should().Contain("/js/color-picker.");

        // A color that was refused comes back in its box to be fixed, but never in the page's styles.
        using HttpResponseMessage refused = await owner.PostFormAsync("/Owner/Theme", new Dictionary<string, string>
        {
            ["Input.PrimaryColor"] = "red;top:0", ["Input.SurfaceColor"] = "#FBF6EC", ["Input.AccentColor"] = "#A34E24"
        }, "/Owner/Theme?handler=SaveColors");
        (await refused.Content.ReadAsStringAsync()).Should().Contain("value=\"red;top:0\"").And.NotContain("--picked: red");
    }

    [Test]
    public async Task APaletteIsUsedStraightFromItsCard()
    {
        const string question = "Replace the colors on the site?";
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync("/Owner/Theme");
        page.Should().Contain("aria-label=\"Use Maple on the site\"")
            .And.NotContain("aria-label=\"Use Airbase on the site\"", "it is in use already")
            .And.NotContain(question, "the colors in use are a palette, so nothing is lost");
        await owner.PostFormAsync("/Owner/Theme", new Dictionary<string, string>(), "/Owner/Theme?handler=Use&key=maple");
        (await factory.CreateBrowser().GetStringAsync("/")).Should().Contain("--color-primary:#3B2318");

        // A palette that was adjusted and then used is nowhere else, so replacing it asks first, on its card and while trying one out.
        await owner.PostFormAsync("/Owner/Theme", new Dictionary<string, string>
        {
            ["Input.PrimaryColor"] = "#3B2318", ["Input.SurfaceColor"] = "#FAF3E6", ["Input.AccentColor"] = "#8A3A0C"
        }, "/Owner/Theme?handler=SaveColors");
        (await factory.CreateBrowser().GetStringAsync("/")).Should().Contain("--color-secondary:#8A3A0C");
        page = await owner.GetStringAsync("/Owner/Theme");
        page.Should().Contain("aria-label=\"Use Maple on the site\"").And.Contain(question);
        await owner.GetAsync("/theme-preview?palette=berry&returnUrl=/About");
        (await owner.GetStringAsync("/About")).Should().Contain(question);
    }

    [Test]
    public async Task ThemeStudioTriesOutSavesAndResetsColors()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        HttpClient visitor = factory.CreateBrowser();
        var warm = new Dictionary<string, string>
        {
            ["Input.PaletteName"] = "Warm Cinnamon",
            ["Input.PrimaryColor"] = "#2c1e16",
            ["Input.SurfaceColor"] = "#faf6f0",
            ["Input.AccentColor"] = "#9e5226"
        };

        // Keeping a palette doesn't change the site.
        using HttpResponseMessage kept = await owner.PostFormAsync("/Owner/Theme", warm, "/Owner/Theme?handler=SavePalette");
        kept.StatusCode.Should().Be(HttpStatusCode.Redirect);
        SavedThemePalette palette = await factory.QueryDbAsync(db => db.SavedThemePalettes.SingleAsync());
        palette.Name.Should().Be("Warm Cinnamon");
        (await visitor.GetStringAsync("/")).Should().Contain("--color-primary:" + SitePalette.Default.Primary);

        // Trying it out changes only what the owner sees, and not the owner's tools.
        using HttpResponseMessage trying = await owner.GetAsync($"/theme-preview?palette=saved-{palette.Id}&returnUrl=/About");
        trying.Headers.Location!.OriginalString.Should().Be("/About");
        (await owner.GetStringAsync("/About")).Should().Contain("--color-primary:#2C1E16").And.Contain("look-preview");
        (await owner.GetStringAsync("/Owner")).Should().Contain("--color-primary:" + SitePalette.Default.Primary);
        (await visitor.GetStringAsync("/About")).Should().NotContain("#2C1E16").And.NotContain("look-preview");

        using HttpResponseMessage used = await owner.PostFormAsync(
            "/Owner/Theme", new Dictionary<string, string>(), $"/Owner/Theme?handler=Use&key=saved-{palette.Id}");
        used.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await visitor.GetStringAsync("/")).Should()
            .Contain("--color-primary:#2C1E16")
            .And.Contain("--color-surface:#FAF6F0")
            .And.Contain("--color-secondary:#9E5226");
        await owner.GetAsync("/edit-site");
        (await owner.GetStringAsync("/")).Should().NotContain("look-preview", "using a palette ends the try-out");

        using HttpResponseMessage reset = await owner.PostFormAsync(
            "/Owner/Theme", new Dictionary<string, string>(), "/Owner/Theme?handler=Reset");
        reset.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await visitor.GetStringAsync("/")).Should().Contain("--color-primary:" + SitePalette.Default.Primary);

        using HttpResponseMessage deleted = await owner.PostFormAsync(
            "/Owner/Theme", new Dictionary<string, string>(), $"/Owner/Theme?handler=DeletePalette&id={palette.Id}");
        deleted.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.SavedThemePalettes.CountAsync())).Should().Be(0);
    }

    // Colors are written into a style block, so anything that isn't a plain color could change the whole page.
    [TestCase("red;}body{display:none")]
    [TestCase("#123456\n")]
    [TestCase("#12G")]
    [TestCase("#FBF6EC")] // Text the same color as the paper.
    public async Task ThemeRefusesColorsThatBreakThePage(string text)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage response = await owner.PostFormAsync(
            "/Owner/Theme",
            new Dictionary<string, string>
            {
                ["Input.PrimaryColor"] = text, ["Input.SurfaceColor"] = "#FBF6EC", ["Input.AccentColor"] = "#A34E24"
            },
            "/Owner/Theme?handler=SaveColors");

        response.StatusCode.Should().Be(HttpStatusCode.OK, "the form is shown again");
        (await factory.QueryDbAsync(db => db.SiteThemes.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task VisitorsCannotTryOutThemes()
    {
        using var factory = new StoreFactory();
        using HttpResponseMessage response = await factory.CreateBrowser().GetAsync("/theme-preview?palette=berry");
        response.Headers.Location!.OriginalString.Should().Contain("/Identity/Account/Login");
    }

    [TestCase("/brand/icon.svg", "image/svg+xml")]
    [TestCase("/brand/sender.svg", "image/svg+xml")]
    [TestCase("/brand/logo.png", "image/png")]
    [TestCase("/brand/app-180.png", "image/png")]
    [TestCase("/brand/app-512.png", "image/png")]
    [TestCase("/site.webmanifest", "application/manifest+json")]
    public async Task BuiltInLogoIsDrawnForTabsPhonesAndEmails(string address, string type)
    {
        using var factory = new StoreFactory();
        using HttpResponseMessage response = await factory.CreateBrowser().GetAsync(address);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be(type);
        (await response.Content.ReadAsByteArrayAsync()).Length.Should().BeGreaterThan(200);
    }

    [Test]
    public async Task PickupDateWizardSupportsVolumePricingOverrideAndDisable()
    {
        using var factory = new StoreFactory();
        int rollId = 0;
        await factory.WithDbAsync(async db =>
        {
            var product = new Product
            { ImagePath = "roll.png", TopDownImagePath = "above.png",
                Name = "Volume Roll",
                PriceCents = 500,
                IsAvailable = true,
                RollingPriceStartQuantity = 4,
                RollingAdditionalPriceCents = 400
            };
            db.Products.Add(product);
            await db.SaveChangesAsync();
            rollId = product.Id;
        });

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        DateOnly overrideDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(6);
        using HttpResponseMessage customPost = await owner.PostFormAsync(
            "/Owner/PickupDateWizard",
            new Dictionary<string, string>
            {
                ["Input.Date"] = overrideDate.ToString("yyyy-MM-dd"),
                ["Input.StartTime"] = "08:00",
                ["Input.EndTime"] = "11:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
                ["Input.IsPublished"] = "true",
                ["Input.Products[0].ProductId"] = rollId.ToString(),
                ["Input.Products[0].Selected"] = "true",
                ["Input.Products[0].StockLimit"] = "20",
                ["Input.Products[0].MaxPerOrder"] = "10",
                ["Input.Products[0].VolumePricingMode"] = "custom",
                ["Input.Products[0].RollingStartOverride"] = "2",
                ["Input.Products[0].RollingAdditionalPriceOverride"] = "3.00"
            });
        customPost.StatusCode.Should().Be(HttpStatusCode.Redirect);

        DateOnly offDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(9);
        using HttpResponseMessage offPost = await owner.PostFormAsync(
            "/Owner/PickupDateWizard",
            new Dictionary<string, string>
            {
                ["Input.Date"] = offDate.ToString("yyyy-MM-dd"),
                ["Input.StartTime"] = "09:00",
                ["Input.EndTime"] = "12:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
                ["Input.IsPublished"] = "true",
                ["Input.Products[0].ProductId"] = rollId.ToString(),
                ["Input.Products[0].Selected"] = "true",
                ["Input.Products[0].StockLimit"] = "20",
                ["Input.Products[0].MaxPerOrder"] = "10",
                ["Input.Products[0].VolumePricingMode"] = "off"
            });
        offPost.StatusCode.Should().Be(HttpStatusCode.Redirect);

        using IServiceScope scope = factory.Services.CreateScope();
        PickupOrders orders = scope.ServiceProvider.GetRequiredService<PickupOrders>();

        // Custom override: 2 * $5.00 + 3 * $3.00 = $19.00
        Order customOrder = await orders.CreateAsync("cust-custom", overrideDate, new Dictionary<int, int> { [rollId] = 5 });
        customOrder.TotalCents.Should().Be(1900);

        // Disabled volume pricing: 5 * $5.00 = $25.00
        Order flatOrder = await orders.CreateAsync("cust-off", offDate, new Dictionary<int, int> { [rollId] = 5 });
        flatOrder.TotalCents.Should().Be(2500);
    }

    [Test]
    public async Task FinancialsStreamlinedSankeyAndTimeframeScopedLedger()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string oldDate = DateTime.UtcNow.AddDays(-60).ToString("yyyy-MM-dd");
        string recentDate = DateTime.UtcNow.AddDays(-2).ToString("yyyy-MM-dd");

        await owner.PostFormAsync(
            "/Owner/Financials",
            new Dictionary<string, string>
            {
                ["Input.Date"] = oldDate,
                ["Input.Category"] = PurchaseCategories.Equipment,
                ["Input.Description"] = "Old mixing bowl",
                ["Input.Amount"] = "40.00"
            },
            "/Owner/Financials?handler=AddPurchase");

        await owner.PostFormAsync(
            "/Owner/Financials",
            new Dictionary<string, string>
            {
                ["QuickPayment.Date"] = recentDate,
                ["QuickPayment.PaymentMethod"] = PaymentMethods.Cash,
                ["QuickPayment.ProductId"] = rollId.ToString(),
                ["QuickPayment.Quantity"] = "6",
                ["QuickPayment.Amount"] = "30.00"
            },
            "/Owner/Financials?handler=AddQuickPayment");

        // 30-day ledger excludes 60-day-old purchase, while All-time ledger still retains it permanently
        string fin30 = await owner.GetStringAsync("/Owner/Financials?range=30d");
        fin30.Should()
            .Contain("Cash")
            .And.NotContain("Old mixing bowl")
            .And.NotContain("chart-channels")
            .And.NotContain("chart-expenses")
            .And.NotContain("Tax set-aside");

        string finAll = await owner.GetStringAsync("/Owner/Financials?range=all");
        finAll.Should().Contain("Old mixing bowl").And.Contain("Equipment");

        // The old cost comes first, so the running total starts below zero, and its month was a loss
        finAll.Should()
            .Contain("id=\"finance-months\"")
            .And.Contain($"{{\"date\":\"{oldDate}\",\"sales\":0,\"kept\":-4000}}")
            .And.Contain($"{{\"date\":\"{recentDate}\",\"sales\":3000,\"kept\":-1000}}")
            .And.Contain("the loss was $10.00");
    }

    [Test]
    public async Task AdminStoreSettingsConfiguresLocationChannelsMaintenanceAndPrivacyDate()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        // Save location, common pickup spot, and time zone
        using HttpResponseMessage locResp = await owner.PostFormAsync(
            "/Owner/Settings",
            new Dictionary<string, string>
            {
                ["Location.BasedLocation"] = "RAF Lakenheath, UK",
                ["Location.CommonPickupLocation"] = "Lakenheath North Gate",
                ["Location.TimeZoneId"] = "Europe/London"
            },
            "/Owner/Settings?handler=SaveLocation");
        locResp.StatusCode.Should().Be(HttpStatusCode.Redirect);

        // Add Phone channel and Instagram channel
        using HttpResponseMessage phoneResp = await owner.PostFormAsync(
            "/Owner/Settings",
            new Dictionary<string, string>
            {
                ["NewChannel.ChannelType"] = ContactChannelTypes.Phone,
                ["NewChannel.Name"] = "Text or Call",
                ["NewChannel.Subtitle"] = "Bake day texts",
                ["NewChannel.Value"] = "+44 7700 900123"
            },
            "/Owner/Settings?handler=AddChannel");
        phoneResp.StatusCode.Should().Be(HttpStatusCode.Redirect);

        // Contact page renders updated location copy & smart phone actions (Copy/Call/Text)
        string contactHtml = WebUtility.HtmlDecode(await factory.CreateBrowser().GetStringAsync("/Contact"));
        contactHtml.Should()
            .Contain("Based in RAF Lakenheath, UK")
            .And.Contain("Lakenheath North Gate")
            .And.Contain("Text or Call")
            .And.Contain("tel:+447700900123")
            .And.Contain("sms:+447700900123");

        // Update Privacy Last Updated from Site Content
        using HttpResponseMessage siteCopyResp = await owner.PostFormAsync(
            "/Owner/SiteContent",
            new Dictionary<string, string>
            {
                ["Copy.HomeAboutHeading"] = "About me",
                ["Copy.HomeAboutBody"] = "Warm rolls",
                ["Copy.FooterAbout"] = "Home bakery",
                ["Copy.AboutHeading"] = "About me",
                ["Copy.AboutIntro"] = "Intro",
                ["Copy.AboutBody"] = "Story",
                ["privacyLastUpdated"] = "2027-01-15"
            },
            "/Owner/SiteContent?handler=Copy");
        siteCopyResp.StatusCode.Should().Be(HttpStatusCode.Redirect);

        string privacyHtml = await factory.CreateBrowser().GetStringAsync("/Privacy");
        privacyHtml.Should().Contain("January 15, 2027").And.Contain("RAF Lakenheath, UK");

        // Enable Maintenance mode in Admin Settings -> guest redirects to /Maintenance, owner still accesses storefront
        using HttpResponseMessage maintResp = await owner.PostFormAsync(
            "/Owner/Settings",
            new Dictionary<string, string>
            {
                ["Maintenance.Enabled"] = "true",
                ["Maintenance.BackDate"] = "2099-02-01"
            },
            "/Owner/Settings?handler=SaveMaintenance");
        maintResp.StatusCode.Should().Be(HttpStatusCode.Redirect);

        HttpClient guest = factory.CreateBrowser();
        (await guest.GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
        (await guest.ReadClosedSignAsync()).Should().Contain("February 1, 2099");
        await owner.GetAsync("/edit-site");
        (await owner.GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task BakePlannerComputesAggregatedGroceryListAndStopsOrdersWithSummaryEmail()
    {
        var fakeEmail = new FakeEmail();
        using var factory = new StoreFactory(
            settings: new Dictionary<string, string?> { ["Email:Owner"] = "owner@example.com" },
            emailDelivery: fakeEmail);

        int classicId = await factory.SeedProductAsync("Classic Roll", 500);
        int mapleId = await factory.SeedProductAsync("Maple Roll", 600);
        DateOnly dropDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(8);
        int pickupDayId = 0;

        await factory.WithDbAsync(async db =>
        {
            db.ProductIngredients.AddRange(
                new ProductIngredient { ProductId = classicId, Name = "Bread Flour", Quantity = 4m, Unit = "cups", PerRolls = 12, Category = IngredientCategories.Baking },
                new ProductIngredient { ProductId = mapleId, Name = "Bread Flour", Quantity = 4m, Unit = "cups", PerRolls = 12, Category = IngredientCategories.Baking },
                new ProductIngredient { ProductId = mapleId, Name = "Maple Syrup", Quantity = 0.5m, Unit = "cups", PerRolls = 6, Category = IngredientCategories.Flavorings });

            var day = new PickupDay
            {
                Date = dropDate,
                Title = "Weekend Bake",
                IsPublished = true,
                OrderCutoffDate = dropDate.AddDays(-1),
                FreeRefundDeadlineDate = dropDate.AddDays(-2),
                CreatedAt = DateTimeOffset.UtcNow,
                Items =
                [
                    new PickupDayItem { ProductId = classicId, StockLimit = 36 },
                    new PickupDayItem { ProductId = mapleId, StockLimit = 24 }
                ]
            };
            db.PickupDays.Add(day);
            await db.SaveChangesAsync();
            pickupDayId = day.Id;

            db.Orders.Add(new Order
            {
                CustomerId = "cust1",
                PickupDate = dropDate,
                PaymentStatus = PaymentStatuses.Paid,
                CreatedAt = DateTimeOffset.UtcNow,
                Items =
                [
                    new OrderItem { ProductId = classicId, ProductName = "Classic Roll", Quantity = 12, UnitPriceCents = 500 },
                    new OrderItem { ProductId = mapleId, ProductName = "Maple Roll", Quantity = 6, UnitPriceCents = 600 }
                ]
            });
            await db.SaveChangesAsync();
        });

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string plannerHtml = await owner.GetStringAsync($"/Owner/Planner?pickupDayId={pickupDayId}");

        // 12 Classic (4 cups) + 6 Maple (2 cups) = 6 cups Bread Flour; 6 Maple = 0.5 cups Maple Syrup; orders still open!
        plannerHtml.Should()
            .Contain("Bread Flour")
            .And.Contain("6 cups")
            .And.Contain("Maple Syrup")
            .And.Contain("&#xBD; cup")
            .And.Contain("Numbers may change");

        // Stop orders manually -> sends ONE closing summary email to owner
        using HttpResponseMessage stopResp = await owner.PostFormAsync(
            $"/Owner/Planner?pickupDayId={pickupDayId}",
            new Dictionary<string, string> { ["pickupDayId"] = pickupDayId.ToString(), ["close"] = "true" },
            "/Owner/Planner?handler=ToggleOrdersClosed");
        stopResp.StatusCode.Should().Be(HttpStatusCode.Redirect);

        fakeEmail.Sent.Should().ContainSingle().Which.Subject.Should().Contain("Orders closed");
        (await factory.QueryDbAsync(db => db.PickupDays.SingleAsync(d => d.Id == pickupDayId)))
            .OrdersClosedManually.Should().BeTrue();
    }

    [Test]
    public async Task CustomBakePipelineNotifiesOwnerCreatesCatalogItemQuotesAndCustomerCanDecline()
    {
        var fakeEmail = new FakeEmail();
        using var factory = new StoreFactory(
            settings: new Dictionary<string, string?> { ["Email:Owner"] = "owner@example.com" },
            emailDelivery: fakeEmail);

        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("customfan@example.com");

        // 1. Customer submits a Custom Bake Request -> owner is notified immediately
        DateOnly desiredDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(12);
        using HttpResponseMessage reqPost = await customer.PostFormAsync(
            "/CustomRequest",
            new Dictionary<string, string>
            {
                ["Input.RequestType"] = CustomRequestTypes.CustomBake,
                ["Input.Name"] = "Taylor",
                ["Input.Email"] = "customfan@example.com",
                ["Input.ApproximateDate"] = desiredDate.ToString("yyyy-MM-dd"),
                ["Input.Description"] = "12 pistachio cardamom rolls for a birthday brunch"
            });
        reqPost.StatusCode.Should().Be(HttpStatusCode.Redirect);

        fakeEmail.Sent.Should().ContainSingle(m => m.To == "owner@example.com" && m.Subject.Contains("custom bake request"));
        CustomRequest req = await factory.QueryDbAsync(db => db.CustomRequests.SingleAsync());
        req.RequestType.Should().Be(CustomRequestTypes.CustomBake);
        req.Status.Should().Be(CustomRequestStatuses.New);

        // 2. Owner adds the custom bake to catalog (archived/private, NOT added to public pickup dates)
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        using HttpResponseMessage catPost = await owner.PostFormAsync(
            $"/Owner/CustomRequests?reviewId={req.Id}",
            new Dictionary<string, string>
            {
                ["CatalogInput.RequestId"] = req.Id.ToString(),
                ["CatalogInput.Name"] = "Pistachio Cardamom Roll",
                ["CatalogInput.StandardPrice"] = "5.50",
                ["CatalogInput.Description"] = "Custom pistachio swirl"
            },
            "/Owner/CustomRequests?handler=AddToCatalog");
        catPost.StatusCode.Should().Be(HttpStatusCode.Redirect);

        Product catalogItem = await factory.QueryDbAsync(db => db.Products.SingleAsync(p => p.Name == "Pistachio Cardamom Roll"));
        catalogItem.IsAvailable.Should().BeFalse("custom bakes added to catalog must not auto-appear in public storefront");

        // 3. Owner approves & sends fixed-price quote -> customer emailed & sees banner on /Orders
        using HttpResponseMessage quotePost = await owner.PostFormAsync(
            $"/Owner/CustomRequests?reviewId={req.Id}",
            new Dictionary<string, string>
            {
                ["QuoteInput.RequestId"] = req.Id.ToString(),
                ["QuoteInput.ApprovedPickupDate"] = desiredDate.ToString("yyyy-MM-dd"),
                ["QuoteInput.StartTime"] = "10:00",
                ["QuoteInput.EndTime"] = "12:00", ["QuoteInput.Location"] = "Front gate", ["QuoteInput.Instructions"] = "Side door",
                ["QuoteInput.OwnerResponse"] = "Happy to bake these for your brunch!",
                ["QuoteInput.Lines[0].ProductId"] = catalogItem.Id.ToString(),
                ["QuoteInput.Lines[0].Quantity"] = "12",
                ["QuoteInput.Lines[0].UnitPrice"] = "5.50"
            },
            "/Owner/CustomRequests?handler=ApproveQuote");
        quotePost.StatusCode.Should().Be(HttpStatusCode.Redirect);

        CustomRequest quoted = await factory.QueryDbAsync(db => db.CustomRequests.Include(r => r.Order).ThenInclude(o => o!.Items).SingleAsync(r => r.Id == req.Id));
        quoted.Status.Should().Be(CustomRequestStatuses.Quoted);
        quoted.QuoteToken.Should().NotBeNullOrEmpty();
        quoted.Order!.IsCustomOrder.Should().BeTrue();
        quoted.Order.TotalCents.Should().Be(12 * 550);

        fakeEmail.Sent.Should().Contain(m => m.To == "customfan@example.com" && m.Subject.Contains("approved"));

        string ordersHtml = await customer.GetStringAsync("/Orders");
        ordersHtml.Should().Contain("Request for").And.Contain("$66.00");

        string customOrderHtml = await customer.GetStringAsync($"/CustomOrder/{quoted.QuoteToken}");
        customOrderHtml.Should().Contain("Pistachio Cardamom Roll").And.Contain("once payment is received");

        // 4. Customer declines the quote -> status becomes RejectedByCustomer & order expires
        using HttpResponseMessage declinePost = await customer.PostFormAsync(
            $"/CustomOrder/{quoted.QuoteToken}",
            new Dictionary<string, string>(),
            $"/CustomOrder/{quoted.QuoteToken}?handler=DeclineQuote");
        declinePost.StatusCode.Should().Be(HttpStatusCode.Redirect);

        CustomRequest rejected = await factory.QueryDbAsync(db => db.CustomRequests.Include(r => r.Order).SingleAsync(r => r.Id == req.Id));
        rejected.Status.Should().Be(CustomRequestStatuses.RejectedByCustomer);
        rejected.Order!.PaymentStatus.Should().Be(PaymentStatuses.Expired);
    }

    [Test]
    public async Task ANewBakeForAPrivateDateHasToBeInTheCatalogBeforeItsPriceIsSent()
    {
        var sent = new FakeEmail();
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Email:Owner"] = "owner@example.com" }, emailDelivery: sent);
        await factory.SeedProductAsync("Classic Roll", 500);
        HttpClient guest = await factory.CreateCustomerBrowserAsync();
        await guest.PostFormAsync("/CustomRequest?reason=date", new Dictionary<string, string>
        {
            ["Input.RequestType"] = CustomRequestTypes.CustomDate, ["Input.Name"] = "Morgan", ["Input.Email"] = "morgan@example.com",
            ["Input.ApproximateDate"] = "2099-02-03", ["Input.Description"] = "A dozen lavender rolls"
        });
        sent.Sent.Should().Contain(m => m.To == "owner@example.com");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(0, "nothing is an order until the owner prices it");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string review = "/Owner/CustomRequests?reviewId=1";
        (await owner.GetStringAsync(review)).Should().Contain("New bake? Add it to your catalog first");

        await QuoteAsync(null);
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(0, "a price can only be for a bake in the catalog");

        await AddAsync();
        await AddAsync();
        Product lavender = await factory.QueryDbAsync(db => db.Products.SingleAsync(p => p.Name == "Lavender Roll"));
        (lavender.IsAvailable, lavender.ImagePath).Should().Be((false, null));
        (await QuoteAsync(lavender.Id)).StatusCode.Should().Be(HttpStatusCode.Redirect);

        CustomRequest quoted = await factory.QueryDbAsync(db => db.CustomRequests.Include(r => r.Order!.Items).SingleAsync());
        quoted.Order!.Items.Single().ProductId.Should().Be(lavender.Id);
        sent.Sent.Should().Contain(m => m.To == "morgan@example.com" && m.Html!.Contains(quoted.QuoteToken!));
        (await guest.GetStringAsync($"/CustomOrder/{quoted.QuoteToken}")).Should().Contain("Lavender Roll");
        HttpClient stranger = factory.CreateBrowser();
        foreach (string page in new[] { "/", "/Catalog", "/CustomRequest" })
        {
            (await stranger.GetStringAsync(page)).Should().NotContain("Lavender Roll");
        }

        Task<HttpResponseMessage> AddAsync() => owner.PostFormAsync(review, new Dictionary<string, string>
        {
            ["CatalogInput.RequestId"] = "1", ["CatalogInput.Name"] = "Lavender Roll", ["CatalogInput.StandardPrice"] = "5.50"
        }, "/Owner/CustomRequests?handler=AddToCatalog");

        Task<HttpResponseMessage> QuoteAsync(int? bake) => owner.PostFormAsync(review, new Dictionary<string, string>
        {
            ["QuoteInput.RequestId"] = "1", ["QuoteInput.ApprovedPickupDate"] = "2099-02-03", ["QuoteInput.StartTime"] = "10:00", ["QuoteInput.EndTime"] = "12:00",
            ["QuoteInput.Location"] = "Front gate", ["QuoteInput.Instructions"] = "Side door", ["QuoteInput.Lines[0].ProductId"] = bake?.ToString() ?? "",
            ["QuoteInput.Lines[0].Quantity"] = "12", ["QuoteInput.Lines[0].UnitPrice"] = "5.50"
        }, "/Owner/CustomRequests?handler=ApproveQuote");
    }

    [Test]
    public async Task SelfServiceRefundBeforeDeadlineRestoresStockAndAdminCanRefundAfterDeadline()
    {
        var stripe = FakeStripe.Accepting();
        var fakeEmail = new FakeEmail();
        using var factory = new StoreFactory(
            settings: FakeStripe.Settings(),
            stripeHandler: stripe,
            emailDelivery: fakeEmail);

        int rollId = await factory.SeedProductAsync("Classic Roll", 500);
        DateOnly openDrop = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10);
        DateOnly closedRefundDrop = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("buyer@example.com");
        string customerId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "buyer@example.com").Select(u => u.Id).SingleAsync());

        int openOrderId = 0;
        int finalOrderId = 0;
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.AddRange(
                new PickupDay
                {
                    Date = openDrop,
                    IsPublished = true,
                    FreeRefundDeadlineDate = openDrop.AddDays(-2),
                    CreatedAt = DateTimeOffset.UtcNow,
                    Items = [new PickupDayItem { ProductId = rollId, StockLimit = 10 }]
                },
                new PickupDay
                {
                    Date = closedRefundDrop,
                    IsPublished = true,
                    FreeRefundDeadlineDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1),
                    CreatedAt = DateTimeOffset.UtcNow,
                    Items = [new PickupDayItem { ProductId = rollId, StockLimit = 10 }]
                });

            var o1 = new Order
            {
                CustomerId = customerId,
                PickupDate = openDrop,
                PaymentStatus = PaymentStatuses.Paid,
                StripePaymentIntentId = "pi_open_1",
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [new OrderItem { ProductId = rollId, ProductName = "Classic Roll", Quantity = 4, UnitPriceCents = 500 }]
            };
            var o2 = new Order
            {
                CustomerId = customerId,
                PickupDate = closedRefundDrop,
                PaymentStatus = PaymentStatuses.Paid,
                StripePaymentIntentId = "pi_final_2",
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [new OrderItem { ProductId = rollId, ProductName = "Classic Roll", Quantity = 2, UnitPriceCents = 500 }]
            };
            db.Orders.AddRange(o1, o2);
            await db.SaveChangesAsync();
            openOrderId = o1.Id;
            finalOrderId = o2.Id;
        });

        // Customer sees Cancel & refund on open order, and a contact link (never the refund date) on a past-deadline order
        string myOrdersHtml = await customer.GetStringAsync("/Orders");
        myOrdersHtml.Should().Contain("Cancel &amp; refund").And.Contain("Ask a question").And.NotContain("final after");

        // Customer self-refunds open order -> calls Stripe /v1/refunds, marks Refunded, stock returns to 10/10!
        using HttpResponseMessage selfRefund = await customer.PostFormAsync(
            "/Orders",
            new Dictionary<string, string>(),
            $"/Orders?handler=SelfRefund&id={openOrderId}");
        selfRefund.StatusCode.Should().Be(HttpStatusCode.Redirect);

        stripe.RefundIds.Should().HaveCount(1);
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync(o => o.Id == openOrderId)))
            .PaymentStatus.Should().Be(PaymentStatuses.Refunded);
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            PickupScheduleService sched = scope.ServiceProvider.GetRequiredService<PickupScheduleService>();
            (await sched.GetPickupDayAsync(openDrop))!.TotalRemaining.Should().Be(10);
        }

        // Customer cannot self-refund past-deadline order
        await customer.PostFormAsync("/Orders", new Dictionary<string, string>(), $"/Orders?handler=SelfRefund&id={finalOrderId}");
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync(o => o.Id == finalOrderId)))
            .PaymentStatus.Should().Be(PaymentStatuses.Paid);

        // Owner CAN refund the past-deadline order via /Owner/Orders
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        using HttpResponseMessage ownerRefund = await owner.PostFormAsync(
            "/Owner/Orders?tab=all",
            new Dictionary<string, string> { ["reason"] = "Customer reached out by email" },
            $"/Owner/Orders?handler=Refund&id={finalOrderId}&tab=all");
        ownerRefund.StatusCode.Should().Be(HttpStatusCode.Redirect);

        stripe.RefundIds.Should().HaveCount(2);
        Order refundedByOwner = await factory.QueryDbAsync(db => db.Orders.SingleAsync(o => o.Id == finalOrderId));
        refundedByOwner.PaymentStatus.Should().Be(PaymentStatuses.Refunded);
        refundedByOwner.RefundedBy.Should().Be(StripeRefunds.ByOwner);
    }

    [Test]
    public async Task PickupDateWizardDefaultsCalendarRefundCutoffAndAnnouncementAndNullRefundCutoffBlocksSelfRefund()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500);
        await factory.WithDbAsync(db => db.PickupDays.ExecuteDeleteAsync());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        // New pickup date defaults: big calendar, segmented volume pricing (no select), free refund ON (3 days prior), announce ON even with 0 subscribers
        string wizardHtml = await owner.GetStringAsync("/Owner/PickupDateWizard");
        wizardHtml.Should()
            .Contain("id=\"wizard-calendar\"")
            .And.Contain("prod-bulk-0")
            .And.Contain("id=\"wiz-allow-refunds\"")
            .And.Contain("id=\"wiz-send-email\"");

        // Verify both AllowFreeRefunds and SendAnnouncement checkboxes are checked by default
        wizardHtml.Should().MatchRegex("id=\"wiz-allow-refunds\"[^>]*checked|checked[^>]*id=\"wiz-allow-refunds\"");
        wizardHtml.Should().MatchRegex("id=\"wiz-send-email\"[^>]*checked|checked[^>]*id=\"wiz-send-email\"");

        // Schedule a pickup date with AllowFreeRefunds = false (even if a date string is supplied) -> persists null FreeRefundDeadlineDate
        DateOnly dropDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10);
        using HttpResponseMessage post = await owner.PostFormAsync(
            "/Owner/PickupDateWizard",
            new Dictionary<string, string>
            {
                ["Input.Date"] = dropDate.ToString("yyyy-MM-dd"),
                ["Input.Title"] = "Final Sale Drop",
                ["Input.StartTime"] = "09:00",
                ["Input.EndTime"] = "12:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
                ["Input.AllowFreeRefunds"] = "false",
                ["Input.FreeRefundDeadlineDate"] = dropDate.AddDays(-3).ToString("yyyy-MM-dd"),
                ["Input.IsPublished"] = "true",
                ["Input.SendAnnouncement"] = "false",
                ["Input.Products[0].ProductId"] = rollId.ToString(),
                ["Input.Products[0].Selected"] = "true",
                ["Input.Products[0].StockLimit"] = "12",
                ["Input.Products[0].MaxPerOrder"] = "6"
            });
        post.StatusCode.Should().Be(HttpStatusCode.Redirect);

        PickupDay saved = await factory.QueryDbAsync(db => db.PickupDays.SingleAsync(d => d.Date == dropDate));
        saved.FreeRefundDeadlineDate.Should().BeNull();

        // Paid order on this date is NOT eligible for customer self-refund when FreeRefundDeadlineDate is null
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("norefund@example.com");
        string customerId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "norefund@example.com").Select(u => u.Id).SingleAsync());
        int orderId = 0;
        await factory.WithDbAsync(async db =>
        {
            var order = new Order
            {
                CustomerId = customerId,
                PickupDate = dropDate,
                PaymentStatus = PaymentStatuses.Paid,
                StripePaymentIntentId = "pi_no_free_refund",
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [new OrderItem { ProductId = rollId, ProductName = "Classic Roll", Quantity = 2, UnitPriceCents = 500 }]
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        });

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            StripeRefunds refunds = scope.ServiceProvider.GetRequiredService<StripeRefunds>();
            Order savedOrder = await factory.QueryDbAsync(db => db.Orders.SingleAsync(o => o.Id == orderId));
            (bool allowed, DateOnly? deadline) = await refunds.GetSelfRefundEligibilityAsync(savedOrder);
            allowed.Should().BeFalse();
            deadline.Should().BeNull();
        }

        // Catalog renders single horizontal pickup date rail with selected card and no duplicate selected-date-banner
        string catalogHtml = await customer.GetStringAsync("/Catalog");
        catalogHtml.Should()
            .Contain("pickup-date-rail")
            .And.Contain("pickup-date-card is-selected")
            .And.Contain("Final Sale Drop")
            .And.NotContain("selected-date-banner");
    }

    [Test]
    public async Task SharedPoolRollCapLimitsOtherFlavorsAndNoFlavorIsCappedAboveTheDay()
    {
        using var factory = new StoreFactory();
        int classicId = await factory.SeedProductAsync("Classic Roll", 500);
        int mapleId = await factory.SeedProductAsync("Maple Roll", 600);
        DateOnly dropDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(9);

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        // A flavor cap above the day's total comes down to the total
        using HttpResponseMessage highCap = await owner.PostFormAsync(
            "/Owner/PickupDateWizard",
            new Dictionary<string, string>
            {
                ["Input.Date"] = dropDate.ToString("yyyy-MM-dd"),
                ["Input.Title"] = "Capped Drop",
                ["Input.StartTime"] = "09:00",
                ["Input.EndTime"] = "12:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
                ["Input.MaxTotalRolls"] = "20",
                ["Input.AllowFreeRefunds"] = "false",
                ["Input.IsPublished"] = "true",
                ["Input.SendAnnouncement"] = "false",
                ["Input.Products[0].ProductId"] = classicId.ToString(),
                ["Input.Products[0].Selected"] = "true",
                ["Input.Products[0].StockLimit"] = "25"
            });
        highCap.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.PickupDayItems.SingleAsync(i => i.PickupDay.Date == dropDate))).StockLimit.Should().Be(20);
        await factory.WithDbAsync(db => db.PickupDays.Where(d => d.Date == dropDate).ExecuteDeleteAsync());

        // Save valid shared cap: 20 total rolls, Classic uncapped, Maple capped at 15
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(new PickupDay
            {
                Date = dropDate,
                Title = "Shared Cap Bake",
                IsPublished = true,
                MaxTotalRolls = 20,
                CreatedAt = DateTimeOffset.UtcNow,
                Items =
                [
                    new PickupDayItem { ProductId = classicId, StockLimit = null },
                    new PickupDayItem { ProductId = mapleId, StockLimit = 15 }
                ]
            });
            db.Orders.Add(new Order
            {
                CustomerId = "c1",
                PickupDate = dropDate,
                PaymentStatus = PaymentStatuses.Paid,
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [new OrderItem { ProductId = classicId, ProductName = "Classic Roll", Quantity = 12, UnitPriceCents = 500 }]
            });
            await db.SaveChangesAsync();
        });

        using IServiceScope scope = factory.Services.CreateScope();
        PickupScheduleService sched = scope.ServiceProvider.GetRequiredService<PickupScheduleService>();
        PickupDaySnapshot snap = (await sched.GetPickupDayAsync(dropDate))!;
        snap.TotalRemaining.Should().Be(8);
        snap.Items.Single(i => i.Product.Id == mapleId).RemainingStock.Should().Be(8,
            "12 Classic sold out of 20 shared pool reduces Maple's remaining capacity to 8");

        string? err = await sched.ValidateOrderForPickupDayAsync(dropDate, new Dictionary<int, int> { [mapleId] = 9 });
        err.Should().Contain("Only 8");
    }

    [Test]
    public async Task ClosedPickupRollsForwardToNextOpenDateAndCartAutoPrunesStaleItems()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500);
        int removedId = await factory.SeedProductAsync("Removed Roll", 500, schedule: false);
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        DateOnly closedDrop = today.AddDays(3);
        DateOnly nextOpenDrop = today.AddDays(10);

        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.AddRange(
                new PickupDay
                {
                    Date = closedDrop,
                    Title = "Closed Bake",
                    IsPublished = true,
                    OrderCutoffDate = today.AddDays(-1),
                    CreatedAt = DateTimeOffset.UtcNow,
                    Items = [new PickupDayItem { ProductId = rollId, StockLimit = 10 }]
                },
                new PickupDay
                {
                    Date = nextOpenDrop,
                    Title = "Next Open Bake",
                    IsPublished = true,
                    OrderCutoffDate = nextOpenDrop.AddDays(-2),
                    CreatedAt = DateTimeOffset.UtcNow,
                    Items = [new PickupDayItem { ProductId = rollId, StockLimit = 12 }]
                });
            await db.SaveChangesAsync();
        });

        HttpClient visitor = factory.CreateBrowser();
        string homeHtml = await visitor.GetStringAsync("/");
        homeHtml.Should().Contain("Next Open Bake").And.NotContain("Closed Bake").And.NotContain("Pre-order cutoff");

        // Add Removed Roll directly in legacy/unscheduled state -> mark it hidden -> top bar bag badge must show 0!
        HttpClient staleClient = factory.CreateBrowser();
        await factory.WithDbAsync(async db =>
        {
            PickupDay open = await db.PickupDays.Include(d => d.Items).SingleAsync(d => d.Date == nextOpenDrop);
            open.Items.Add(new PickupDayItem { ProductId = removedId, StockLimit = 5 });
            await db.SaveChangesAsync();
        });
        await staleClient.PostFormAsync(
            "/Catalog",
            new Dictionary<string, string>
            {
                ["productId"] = removedId.ToString(),
                ["quantity"] = "5",
                ["pickupDate"] = nextOpenDrop.ToString("yyyy-MM-dd")
            },
            "/Cart?handler=Add");

        // Now remove that item from the pickup menu
        await factory.WithDbAsync(async db =>
        {
            PickupDayItem item = await db.PickupDayItems.SingleAsync(i => i.ProductId == removedId);
            db.PickupDayItems.Remove(item);
            await db.SaveChangesAsync();
        });

        string catalogHtml = await staleClient.GetStringAsync("/Catalog");
        catalogHtml.Should().Contain("data-cart-count>0</span>");
        (await staleClient.GetStringAsync("/Cart")).Should().Contain("Your cart is empty");
    }

    [Test]
    public async Task SelfRefundBlocksReadyOrdersCustomOrdersAndWrongCustomer()
    {
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(settings: FakeStripe.Settings(), stripeHandler: stripe);

        int rollId = await factory.SeedProductAsync("Classic Roll", 500);
        DateOnly dropDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10);

        HttpClient alice = factory.CreateBrowser();
        await alice.RegisterAsync("alice@example.com");
        string aliceId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "alice@example.com").Select(u => u.Id).SingleAsync());

        HttpClient bob = factory.CreateBrowser();
        await bob.RegisterAsync("bob@example.com");

        int collectedOrderId = 0;
        int customOrderId = 0;
        int pendingOrderId = 0;
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(new PickupDay
            {
                Date = dropDate,
                IsPublished = true,
                FreeRefundDeadlineDate = dropDate.AddDays(-2),
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [new PickupDayItem { ProductId = rollId, StockLimit = 20 }]
            });
            var collected = new Order
            {
                CustomerId = aliceId, PickupDate = dropDate, PaymentStatus = PaymentStatuses.Paid,
                FulfillmentStatus = FulfillmentStatuses.Collected, StripePaymentIntentId = "pi_collected",
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [new OrderItem { ProductId = rollId, ProductName = "Classic Roll", Quantity = 1, UnitPriceCents = 500 }]
            };
            var custom = new Order
            {
                CustomerId = aliceId, PickupDate = dropDate, PaymentStatus = PaymentStatuses.Paid,
                IsCustomOrder = true, StripePaymentIntentId = "pi_custom",
                CreatedAt = DateTimeOffset.UtcNow,
                Items = [new OrderItem { ProductId = rollId, ProductName = "Classic Roll", Quantity = 1, UnitPriceCents = 500 }]
            };
            var ok = new Order
            {
                CustomerId = aliceId, PickupDate = dropDate, PaymentStatus = PaymentStatuses.Paid,
                StripePaymentIntentId = "pi_ok", CreatedAt = DateTimeOffset.UtcNow,
                Items = [new OrderItem { ProductId = rollId, ProductName = "Classic Roll", Quantity = 1, UnitPriceCents = 500 }]
            };
            db.Orders.AddRange(collected, custom, ok);
            await db.SaveChangesAsync();
            collectedOrderId = collected.Id;
            customOrderId = custom.Id;
            pendingOrderId = ok.Id;
        });

        // Bob cannot refund Alice's order
        using HttpResponseMessage bobAttempt = await bob.PostFormAsync("/Orders", new Dictionary<string, string>(), $"/Orders?handler=SelfRefund&id={pendingOrderId}");
        bobAttempt.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Alice cannot self-refund a picked up or custom order
        await alice.PostFormAsync("/Orders", new Dictionary<string, string>(), $"/Orders?handler=SelfRefund&id={collectedOrderId}");
        await alice.PostFormAsync("/Orders", new Dictionary<string, string>(), $"/Orders?handler=SelfRefund&id={customOrderId}");
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync(o => o.Id == collectedOrderId))).PaymentStatus.Should().Be(PaymentStatuses.Paid);
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync(o => o.Id == customOrderId))).PaymentStatus.Should().Be(PaymentStatuses.Paid);
        stripe.RefundIds.Should().BeEmpty();
    }

    [Test]
    public async Task NextOrderTallyAggregatesInPickupWizardAndArchivesOnPublish()
    {
        using var factory = new StoreFactory();
        int classicId = await factory.SeedProductAsync("Classic Roll", 500);
        int mapleId = await factory.SeedProductAsync("Maple Roll", 600);

        HttpClient guest = await factory.CreateCustomerBrowserAsync();
        using HttpResponseMessage submit = await guest.PostFormAsync(
            "/CustomRequest?reason=next-order",
            new Dictionary<string, string>
            {
                ["Input.RequestType"] = CustomRequestTypes.CatalogRequest,
                ["Input.Name"] = "Jordan",
                ["Input.Email"] = "jordan@example.com",
                ["Input.RequestedItems[0].ProductId"] = classicId.ToString(),
                ["Input.RequestedItems[0].Quantity"] = "6",
                ["Input.RequestedItems[1].ProductId"] = mapleId.ToString(),
                ["Input.RequestedItems[1].Quantity"] = "4",
                ["Input.Description"] = "Please bring back lemon glaze too!"
            },
            "/CustomRequest?reason=next-order");
        submit.Location().Should().StartWith("/CustomRequestSent?conversation=", "a typed idea needs an answer");

        (await factory.QueryDbAsync(db => db.NextOrderRequests.Include(r => r.Items).CountAsync())).Should().Be(1);

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/Owner/CustomRequests?tab=tally")).Should()
            .Contain("Classic Roll")
            .And.Contain("lemon glaze");
        (await owner.GetStringAsync("/Owner/PickupDateWizard")).Should()
            .Contain("Asked for from your catalog")
            .And.Contain("Please bring back lemon glaze too!")
            .And.Contain("6 requested");
        int idea = await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.Id).SingleAsync());
        (await owner.GetStringAsync($"/Owner/CustomRequests?reviewId={idea}")).Should()
            .Contain($"<option value=\"{classicId}\" selected", "the price form starts with the bakes they picked")
            .And.Contain($"<option value=\"{mapleId}\" selected");

        // Publishing a new pickup date archives the tally when ClearNextOrderTally is true
        DateOnly dropDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(8);
        using HttpResponseMessage publish = await owner.PostFormAsync(
            "/Owner/PickupDateWizard",
            new Dictionary<string, string>
            {
                ["Input.Date"] = dropDate.ToString("yyyy-MM-dd"),
                ["Input.Title"] = "New Tally Bake",
                ["Input.StartTime"] = "09:00",
                ["Input.EndTime"] = "12:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
                ["Input.AllowFreeRefunds"] = "false",
                ["Input.IsPublished"] = "true",
                ["Input.SendAnnouncement"] = "false",
                ["Input.ClearNextOrderTally"] = "true",
                ["Input.Products[0].ProductId"] = classicId.ToString(),
                ["Input.Products[0].Selected"] = "true"
            });
        publish.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.NextOrderRequests.SingleAsync())).ArchivedAt.Should().NotBeNull();
    }

    [Test]
    public async Task CustomDateQuoteIncludesOptionalPrivatePickupServiceFee()
    {
        var fakeEmail = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: fakeEmail);
        int rollId = await factory.SeedProductAsync("Classic Roll", 500);
        DateOnly reqDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14);

        HttpClient guest = await factory.CreateCustomerBrowserAsync();
        await guest.PostFormAsync(
            "/CustomRequest?reason=date",
            new Dictionary<string, string>
            {
                ["Input.RequestType"] = CustomRequestTypes.CustomDate,
                ["Input.Name"] = "Morgan",
                ["Input.Email"] = "morgan@example.com",
                ["Input.ApproximateDate"] = reqDate.ToString("yyyy-MM-dd"),
                ["Input.Description"] = "Private Friday morning pickup"
            },
            "/CustomRequest?reason=date");

        CustomRequest req = await factory.QueryDbAsync(db => db.CustomRequests.SingleAsync());
        req.RequestType.Should().Be(CustomRequestTypes.CustomDate);

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        using HttpResponseMessage quote = await owner.PostFormAsync(
            $"/Owner/CustomRequests?reviewId={req.Id}",
            new Dictionary<string, string>
            {
                ["QuoteInput.RequestId"] = req.Id.ToString(),
                ["QuoteInput.ApprovedPickupDate"] = reqDate.ToString("yyyy-MM-dd"),
                ["QuoteInput.StartTime"] = "09:00",
                ["QuoteInput.EndTime"] = "11:00", ["QuoteInput.Location"] = "Front gate", ["QuoteInput.Instructions"] = "Side door",
                ["QuoteInput.ServiceFee"] = "15.00",
                ["QuoteInput.Lines[0].ProductId"] = rollId.ToString(),
                ["QuoteInput.Lines[0].Quantity"] = "6",
                ["QuoteInput.Lines[0].UnitPrice"] = "5.00"
            },
            "/Owner/CustomRequests?handler=ApproveQuote");
        quote.StatusCode.Should().Be(HttpStatusCode.Redirect);

        CustomRequest quoted = await factory.QueryDbAsync(db => db.CustomRequests.Include(r => r.Order).ThenInclude(o => o!.Items).SingleAsync(r => r.Id == req.Id));
        quoted.ServiceFeeCents.Should().Be(1500);
        quoted.Order!.TotalCents.Should().Be(6 * 500 + 1500);
        quoted.Order.Items.Should().Contain(i => i.ProductName == "Private pickup service fee" && i.UnitPriceCents == 1500);

        string quotePage = await guest.GetStringAsync($"/CustomOrder/{quoted.QuoteToken}");
        quotePage.Should().Contain("Private pickup service fee").And.Contain("$45.00");
    }

    [Test]
    public async Task OwnerCustomizesHomepagePhotosAndCopySavePreservesThem()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string page = "/Owner/SiteContent";

        byte[] png = await TestIcons.PngAsync();
        using (var form = new MultipartFormDataContent
               {
                   { new StringContent(await owner.TokenAsync(page)), "__RequestVerificationToken" },
                   { new StringContent(string.Empty), "Photos.HeroPick" },
                   { new ByteArrayContent(png), "Photos.HeroUpload", "hero.png" }
               })
        {
            (await owner.PostAsync(page + "?handler=Photos", form)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        }

        SiteCopy saved = await factory.QueryDbAsync(db => db.SiteCopy.SingleAsync());
        saved.HeroPhotoPath.Should().NotBeNullOrWhiteSpace();
        string heroUrl = "/media/" + saved.HeroPhotoPath;
        (await factory.CreateBrowser().GetAsync(heroUrl)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Saving written copy preserves the uploaded hero photo
        await owner.PostFormAsync(
            page,
            new Dictionary<string, string>
            {
                ["Copy.HomeAboutHeading"] = "Updated heading",
                ["Copy.HomeAboutBody"] = "Updated body",
                ["Copy.AboutHeading"] = "About heading",
                ["Copy.AboutIntro"] = "About intro",
                ["Copy.AboutBody"] = "About body",
                ["Copy.FooterAbout"] = "Footer about"
            },
            page + "?handler=Copy");
        (await factory.QueryDbAsync(db => db.SiteCopy.SingleAsync())).HeroPhotoPath.Should().Be(saved.HeroPhotoPath);

        // Owner sees Change photo links on /, guest does NOT
        await owner.GetAsync("/edit-site");
        (await owner.GetStringAsync("/")).Should().Contain("Change main photo").And.Contain(heroUrl);
        (await factory.CreateBrowser().GetStringAsync("/")).Should().NotContain("Change main photo").And.Contain(heroUrl);
    }
}
