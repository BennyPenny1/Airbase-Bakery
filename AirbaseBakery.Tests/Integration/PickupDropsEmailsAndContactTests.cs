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
                ["Input.Email"] = "fan@example.com",
                ["Input.Password"] = StoreFactory.CustomerPassword,
                ["Input.ConfirmPassword"] = StoreFactory.CustomerPassword,
                ["Input.NotifyNewPickupDates"] = "true"
            });
        reg.StatusCode.Should().Be(HttpStatusCode.Redirect);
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
                ["Input.EndTime"] = "12:00",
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
                ["Input.EmailSubject"] = "Saturday rolls are live!",
                ["Input.EmailHeadline"] = "Fresh Saturday Bake",
                ["Input.EmailBody"] = "Warm cinnamon rolls ready for Saturday morning pickup.",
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
            .And.Contain("Limit 4 per order")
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
                ["Input.Email"] = "alerts@example.com",
                ["Input.Password"] = StoreFactory.CustomerPassword,
                ["Input.ConfirmPassword"] = StoreFactory.CustomerPassword,
                ["Input.NotifyNewPickupDates"] = "true"
            });

        PickupSubscriber sub = await factory.QueryDbAsync(db => db.PickupSubscribers.SingleAsync());
        sub.IsSubscribed.Should().BeTrue();

        string unsubPage = await customer.GetStringAsync($"/Unsubscribe?token={sub.UnsubscribeToken}");
        unsubPage.Should().Contain("You've been unsubscribed");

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

        ContactMessage saved = await factory.QueryDbAsync(db => db.ContactMessages.SingleAsync());
        saved.Name.Should().Be("Jamie");
        saved.Topic.Should().Be("Allergens & ingredients");
        fakeEmail.Sent.Should().ContainSingle().Which.To.Should().Be("baker@example.com");

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string inboxHtml = await owner.GetStringAsync("/Owner/Orders?tab=messages");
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
            .And.Contain("chart-monthly-pnl")
            .And.Contain("chart-cumulative-growth");

        string ledgerCsv = await owner.GetStringAsync("/Owner/Financials?handler=ExportLedgerCsv");
        ledgerCsv.Should().Contain("Kraft bakery boxes").And.Contain("Venmo").And.Contain("60.00");

        string pnlCsv = await owner.GetStringAsync("/Owner/Financials?handler=ExportMonthlyPnlCsv");
        pnlCsv.Should().Contain("CumulativeNetUSD").And.Contain("36.00");
    }

    [Test]
    public async Task SurprisePageIsStandaloneAndAccessibleDuringMaintenance()
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true" });
        HttpClient visitor = factory.CreateBrowser();

        using HttpResponseMessage response = await visitor.GetAsync("/suprise");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        html.Should()
            .Contain("Merry Christmas, nerd.")
            .And.Contain("From your favorite brother")
            .And.Contain("I made you a website, would you like to see it?")
            .And.Contain("No, you still need to grow up")
            .And.Contain("Fine, I forgive you, I guess.")
            .And.Contain("Have you learned your lesson?")
            .And.Contain("I will now begrudgingly take you to your gift.")
            .And.NotContain("site-footer", "the surprise page is segmented off from the rest of the app");

        using HttpResponseMessage alias = await visitor.GetAsync("/surprise");
        alias.StatusCode.Should().Be(HttpStatusCode.Redirect);
        alias.Location().Should().Be("/suprise");
    }

    [Test]
    public async Task CustomPickupDateRequestPageExplainsNonGuaranteedAvailability()
    {
        using var factory = new StoreFactory();
        HttpClient guest = factory.CreateBrowser();

        string html = await guest.GetStringAsync("/CustomRequest?reason=date");
        html.Should()
            .Contain("Request a custom pickup date")
            .And.Contain("Requested pickup date")
            .And.Contain("can't guarantee availability");
    }

    [Test]
    public async Task ThemeStudioSavesCustomColorsAndResetsToDefaults()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string themeHtml = await owner.GetStringAsync("/Owner/Theme");
        themeHtml.Should().Contain("Theme &amp; Logos").And.Contain("Okapi Default").And.NotContain("Homepage hero photo");

        // Save a named custom palette with all 14 Okapi color tokens and verify it activates and persists
        using HttpResponseMessage savePalette = await owner.PostFormAsync(
            "/Owner/Theme",
            new Dictionary<string, string>
            {
                ["Input.PaletteName"] = "Warm Cinnamon",
                ["Input.PrimaryColor"] = "#7c4324",
                ["Input.SecondaryColor"] = "#261810",
                ["Input.TertiaryColor"] = "#3d2113",
                ["Input.NeutralColor"] = "#faf6f0",
                ["Input.AccentSunflowerColor"] = "#d49b38",
                ["Input.AccentButterColor"] = "#f5e6c8",
                ["Input.AccentOrangeColor"] = "#b85d19",
                ["Input.AccentFuchsiaColor"] = "#d97762",
                ["Input.AccentIceColor"] = "#e8ece8",
                ["Input.AccentCyanColor"] = "#5ba49c",
                ["Input.AccentBlushColor"] = "#f3d8cf",
                ["Input.AccentLavenderColor"] = "#b39bc8",
                ["Input.WineColor"] = "#6b1d28",
                ["Input.MidnightColor"] = "#1c1410"
            },
            "/Owner/Theme?handler=SavePalette");
        savePalette.StatusCode.Should().Be(HttpStatusCode.Redirect);

        SavedThemePalette created = await factory.QueryDbAsync(db => db.SavedThemePalettes.SingleAsync());
        created.Name.Should().Be("Warm Cinnamon");

        string homeHtml = await factory.CreateBrowser().GetStringAsync("/");
        homeHtml.Should()
            .Contain("--color-6:#7c4324")
            .And.Contain("--color-2:#261810")
            .And.Contain("--color-1:#faf6f0")
            .And.Contain("--color-14:#1c1410");

        using HttpResponseMessage reset = await owner.PostFormAsync(
            "/Owner/Theme",
            new Dictionary<string, string>(),
            "/Owner/Theme?handler=Reset");
        reset.StatusCode.Should().Be(HttpStatusCode.Redirect);

        string resetHomeHtml = await factory.CreateBrowser().GetStringAsync("/");
        resetHomeHtml.Should().Contain("--color-6:#e0007a").And.NotContain("#7c4324");

        // Delete custom saved palette cleanly
        using HttpResponseMessage delPalette = await owner.PostFormAsync(
            "/Owner/Theme",
            new Dictionary<string, string>(),
            $"/Owner/Theme?handler=DeletePalette&id={created.Id}");
        delPalette.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.SavedThemePalettes.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task PickupDateWizardSupportsVolumePricingOverrideAndDisable()
    {
        using var factory = new StoreFactory();
        int rollId = 0;
        await factory.WithDbAsync(async db =>
        {
            var product = new Product
            {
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
                ["Input.EndTime"] = "11:00",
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
                ["Input.EndTime"] = "12:00",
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
        privacyHtml.Should().Contain("15 January 2027").And.Contain("RAF Lakenheath, UK");

        // Enable Maintenance mode in Admin Settings -> guest redirects to /Maintenance, owner still accesses storefront
        using HttpResponseMessage maintResp = await owner.PostFormAsync(
            "/Owner/Settings",
            new Dictionary<string, string>
            {
                ["Maintenance.Enabled"] = "true",
                ["Maintenance.BackDate"] = "2027-02-01"
            },
            "/Owner/Settings?handler=SaveMaintenance");
        maintResp.StatusCode.Should().Be(HttpStatusCode.Redirect);

        HttpClient guest = factory.CreateBrowser();
        (await guest.GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
        (await guest.GetStringAsync("/Maintenance")).Should().Contain("February 1, 2027");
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
            .And.Contain("0.5 cups")
            .And.Contain("subject to change");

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

        fakeEmail.Sent.Should().ContainSingle(m => m.To == "owner@example.com" && m.Subject.Contains("Custom Bake Request"));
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
                ["QuoteInput.EndTime"] = "12:00",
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
        ordersHtml.Should().Contain("custom order is approved").And.Contain("$66.00");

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

        // Customer sees Cancel & refund on open order, and "All orders are final" on past-deadline order
        string myOrdersHtml = await customer.GetStringAsync("/Orders");
        myOrdersHtml.Should().Contain("Cancel &amp; refund").And.Contain("All orders are final after");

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
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        // New pickup date defaults: big calendar, segmented volume pricing (no select), free refund ON (3 days prior), announce ON even with 0 subscribers
        string wizardHtml = await owner.GetStringAsync("/Owner/PickupDateWizard");
        wizardHtml.Should()
            .Contain("id=\"wizard-calendar\"")
            .And.Contain("wiz-vol-segmented")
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
                ["Input.EndTime"] = "12:00",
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
}
