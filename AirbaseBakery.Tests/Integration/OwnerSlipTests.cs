using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.UI.Pages.Owner;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

/// <summary>What the owner is told, or stopped from doing, when a change has an effect they may not expect.</summary>
public class OwnerSlipTests
{
    private const string Wizard = "/Owner/PickupDateWizard";

    private static DateTimeOffset At(int year, int month, int day) => new(year, month, day, 12, 0, 0, TimeSpan.Zero);

    private static async Task<string> TextAsync(HttpClient browser, string url) => WebUtility.HtmlDecode(await browser.GetStringAsync(url));

    private static async Task<int> BakeAsync(StoreFactory factory, string name, params string[] seasons)
    {
        var bake = new Product { Name = name, PriceCents = 500, IsAvailable = true, SeasonKeys = [.. seasons], ImagePath = "roll.png", Images = [new ProductImage { ImagePath = "roll.png" }] };
        await factory.WithDbAsync(async db =>
        {
            db.Products.Add(bake);
            await db.SaveChangesAsync();
        });
        return bake.Id;
    }

    private static Dictionary<string, string> DateForm(DateOnly date, params int[] bakes)
    {
        var form = new Dictionary<string, string>
        {
            ["Input.Date"] = date.ToString("yyyy-MM-dd"), ["Input.StartTime"] = "09:00", ["Input.EndTime"] = "12:00", ["Input.Location"] = "Front gate",
            ["Input.Instructions"] = "Side door", ["Input.IsPublished"] = "true", ["Input.SendAnnouncement"] = "false"
        };
        for (int i = 0; i < bakes.Length; i++)
        {
            form[$"Input.Products[{i}].ProductId"] = $"{bakes[i]}";
            form[$"Input.Products[{i}].Selected"] = "true";
        }

        return form;
    }

    [TestCase("2028-10-01", "2028-11-03")]
    [TestCase("2028-09-28", "2028-11-03")]
    public async Task PlanningNextYearsSeasonDoesntSendThisYearsMessageAgain(string first, string last)
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(FakeStripe.Settings(), emailDelivery: email, clock: new TestClock(At(2027, 11, 2)));
        await factory.CreateBrowser().RegisterAsync("kim@example.com");
        int bake = await BakeAsync(factory, "Pumpkin");
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(new PickupDay { Date = new(2027, 11, 20), IsPublished = true, Location = "Gate", Instructions = "Door", Items = [new() { ProductId = bake }] });
            db.SeasonMessages.Add(new SeasonMessage { SeasonKey = "halloween", IsOn = true, SentForRun = new(2027, 10, 1) });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        email.Sent.Clear();

        const string page = "/Owner/Season?key=halloween";
        await owner.PostFormAsync(page, new() { ["Input.LookOn"] = "true", ["Input.MessageOn"] = "true", ["Input.FirstDay"] = first, ["Input.LastDay"] = last }, page + "&handler=Save");

        (await factory.QueryDbAsync(db => db.SeasonShifts.CountAsync())).Should().Be(1);
        email.Sent.Should().BeEmpty();
    }

    [TestCase(null)]
    [TestCase("halloween")]
    public async Task ABakeItsSeasonArchivedComesBackWhenItsSeasonsChange(string? added)
    {
        var clock = new TestClock(At(2027, 10, 5));
        using var factory = new StoreFactory(clock: clock);
        int id = await BakeAsync(factory, "Spice", "christmas");
        await factory.WithDbAsync(db => db.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.IsAvailable, false).SetProperty(p => p.WasInSeason, false)));
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        var form = new Dictionary<string, string> { ["Input.Id"] = $"{id}", ["Input.Name"] = "Spice", ["Input.Price"] = "5.00", ["Input.MinimumQuantity"] = "1", ["Input.IsArchived"] = "true" };
        if (added is not null)
        {
            (form["Input.SeasonKeys[0]"], form["Input.SeasonKeys[1]"]) = ("christmas", added);
        }

        await owner.PostFormAsync($"/Owner/ProductEdit?id={id}", form);

        (await factory.QueryDbAsync(db => db.Products.SingleAsync())).IsAvailable.Should().BeTrue();
        (await TextAsync(owner, "/Owner/Products")).Should().Contain("no longer archived");
    }

    [Test]
    public async Task ABakeNobodyCanBuyEnoughOfIsSoldOutAndTheOwnerIsTold()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        int id = await factory.SeedProductAsync();
        await factory.WithDbAsync(db => db.PickupDayItems.ExecuteUpdateAsync(s => s.SetProperty(i => i.MaxPerOrder, 4)));
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync($"/Owner/ProductEdit?id={id}", new() { ["Input.Id"] = $"{id}", ["Input.Name"] = "Classic roll", ["Input.Price"] = "4.25", ["Input.MinimumQuantity"] = "6" });

        (await TextAsync(owner, "/Owner/Products")).Should().Contain("Nobody can buy it on");
        using IServiceScope scope = factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<PickupScheduleService>().GetPickupDayAsync(StoreFactory.OpenPickupDate))!.IsSoldOut.Should().BeTrue();
    }

    [Test]
    public async Task ADateNobodyCanOrderForIsntCalledOpen()
    {
        using var factory = new StoreFactory(clock: new TestClock(At(2027, 7, 20)));
        int id = await BakeAsync(factory, "Roll");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Dictionary<string, string> form = DateForm(new(2027, 7, 24), id);
        form["Input.OrderCutoffDate"] = "2027-07-18";
        await owner.PostFormAsync(Wizard, form);

        (await TextAsync(owner, "/Owner/PickupDates")).Should().Contain("nobody can order for it yet").And.NotContain("is open for orders");
    }

    [Test]
    public async Task AWrongDateOrTheSameBakeTwiceIsCaught()
    {
        using var factory = new StoreFactory(clock: new TestClock(At(2027, 7, 20)));
        int id = await BakeAsync(factory, "Roll");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.PostFormAsync(Wizard, DateForm(new(9999, 12, 31), id))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.PostFormAsync(Wizard, DateForm(new(2027, 7, 24), id, id))).StatusCode.Should().Be(HttpStatusCode.Redirect);
        PickupDay day = await factory.QueryDbAsync(db => db.PickupDays.Include(d => d.Items).SingleAsync());
        day.Items.Should().ContainSingle();

        Dictionary<string, string> moved = DateForm(new(2027, 7, 10), id);
        moved["Input.Id"] = $"{day.Id}";
        (await owner.PostFormAsync($"{Wizard}/{day.Id}", moved)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.QueryDbAsync(db => db.PickupDays.SingleAsync())).Date.Should().Be(new DateOnly(2027, 7, 24));
    }

    [Test]
    public async Task TheOwnerIsToldWhenALimitIsBelowWhatIsSoldAndWhichDatesLoseABake()
    {
        using var factory = new StoreFactory();
        int sold = await factory.SeedProductAsync("Aroll"), other = await factory.SeedProductAsync("Broll");
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(new Order { CustomerId = "x", PickupDate = StoreFactory.OpenPickupDate, PaymentStatus = PaymentStatuses.Paid, Items = [new() { ProductId = sold, ProductName = "Aroll", Quantity = 9, UnitPriceCents = 100, LineTotalCents = 900 }] });
            await db.SaveChangesAsync();
        });
        int day = (await factory.QueryDbAsync(db => db.PickupDays.SingleAsync())).Id;
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Dictionary<string, string> form = DateForm(StoreFactory.OpenPickupDate, sold, other);
        (form["Input.Id"], form["Input.Products[0].StockLimit"]) = ($"{day}", "2");
        await owner.PostFormAsync($"{Wizard}/{day}", form);
        (await TextAsync(owner, "/Owner/PickupDates")).Should().Contain("Aroll: 9 are already taken, more than its limit.");

        await owner.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Delete&id={other}");
        (await TextAsync(owner, "/Owner/Products")).Should().Contain("Broll was deleted. It's off the lineup for");
    }

    [Test]
    public async Task ACostFromTheYear26IsRefused()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync("/Owner/Financials", new() { ["Input.Date"] = "0026-12-28", ["Input.Description"] = "Flour", ["Input.Amount"] = "5" }, "/Owner/Financials?handler=AddPurchase");
        (await factory.QueryDbAsync(db => db.Purchases.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task AnOldOrderWithSomethingAddedSortsAsTheNewest()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            for (int i = 1; i <= 3; i++)
            {
                db.Orders.Add(new Order { CustomerId = i == 2 ? "b" : "a", PickupDate = StoreFactory.OpenPickupDate, PaymentStatus = PaymentStatuses.Paid, PaidAt = DateTimeOffset.UtcNow, Items = [new() { ProductName = "Roll", Quantity = 1, UnitPriceCents = 400, LineTotalCents = 400 }] });
                await db.SaveChangesAsync();
            }
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string page = await owner.GetStringAsync("/Owner/Orders?tab=all");
        Regex.Matches(page, "data-order=\"(\\d+)\"").Select(m => m.Groups[1].Value).Should().Equal("3", "2");
    }

    [Test]
    public async Task WhatSheKeepsAddsUpWhenAnOfferFromLastYearWasPaidBack()
    {
        using var factory = new StoreFactory(clock: new TestClock(At(2027, 1, 5)));
        DateOnly pickup = new(2027, 1, 9);
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(new Order { CustomerId = "c", PickupDate = pickup, PaymentStatus = PaymentStatuses.Paid, PaidAt = At(2026, 12, 30), PromoCode = "R", IsReward = true, DiscountCents = 1000, Items = [new() { ProductName = "Roll", Quantity = 4, UnitPriceCents = 500, LineTotalCents = 2000, UnitCostCents = 0 }] });
            db.Orders.Add(new Order
            {
                CustomerId = "c", PickupDate = pickup, PaymentStatus = PaymentStatuses.Paid, PaidAt = At(2027, 1, 2), PromoCode = "P", DiscountCents = 600,
                Items = [new() { ProductName = "Roll", Quantity = 4, UnitPriceCents = 500, LineTotalCents = 2000, UnitCostCents = 0 }, new() { ProductName = "Reward taken off: A free bake", Charge = OfferCharges.RewardBack, Quantity = 1, UnitPriceCents = 1000, LineTotalCents = 1000, IsFee = true }]
            });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string page = await TextAsync(owner, "/Owner/Financials?range=month");
        page.Should().Contain("$24.00");
        Regex.Replace(page, "<[^>]+>|\\s+", " ").Should().MatchRegex("What you keep\\W{1,10}\\$24\\.00");
    }

    [TestCase(0.001, "cups", "¼ cup")]
    [TestCase(1.001, "cups", "1 cup")]
    [TestCase(1.2, "cups", "1 ¼ cups")]
    public void TinyAmountsAreStillOnTheShoppingList(decimal amount, string unit, string shown) =>
        PlannerModel.AmountToBuy(amount, unit).Should().Be(shown);
}
