using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Opening a pickup date should take as little typing as possible, and never quietly do the wrong thing.</summary>
public class PickupDatePlanningTests
{
    private const string Wizard = "/Owner/PickupDateWizard";
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    [Test]
    public async Task ANewDateStartsAsACopyOfTheLastOneAWeekLater()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500, schedule: false);
        int otherId = await factory.SeedProductAsync("Left Out Roll", 500, schedule: false);
        DateOnly last = Today.AddDays(10);
        await AddDateAsync(factory, last, rollId);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync(Wizard);

        page.Should().Contain($"value=\"{last.AddDays(7):yyyy-MM-dd}\"")
            .And.MatchRegex("id=\"wiz-max-rolls\"[^>]*value=\"48\"|value=\"48\"[^>]*id=\"wiz-max-rolls\"")
            .And.Contain("value=\"30\"", "the flavor limit is copied");
        SelectedIn(page, 0, 1).Should().BeEquivalentTo([rollId]);
        SelectedIn(page, 0, 1).Should().NotContain(otherId);
        page.Should().NotMatchRegex("SalePrice\"[^>]*value=\"4.00\"", "a sale is a one-off");
    }

    [Test]
    public async Task DoItAgainOpensACopyOfThatDate()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500, schedule: false);
        int id = await AddDateAsync(factory, Today.AddDays(10), rollId);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync("/Owner/PickupDates")).Should().Contain($"href=\"{Wizard}?copy={id}\"");
        (await owner.GetStringAsync($"{Wizard}?copy={id}")).Should().Contain("Filled in from");
    }

    [Test]
    public async Task RepeatingWeeklySkipsWeeksThatAreTakenOrOff()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500, schedule: false);
        DateOnly first = Today.AddDays(10);
        await AddDateAsync(factory, first.AddDays(7), rollId);
        await factory.WithDbAsync(async db =>
        {
            db.BlockedDates.Add(new BlockedDate { Date = first.AddDays(14) });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        Dictionary<string, string> form = Form(first, rollId);
        form["Input.RepeatWeeks"] = "3";
        form["Input.OrderCutoffDate"] = first.AddDays(-2).ToString("yyyy-MM-dd");
        using HttpResponseMessage response = await owner.PostFormAsync(Wizard, form);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect);

        List<PickupDay> days = await factory.QueryDbAsync(db => db.PickupDays.Include(d => d.Items).OrderBy(d => d.Date).ToListAsync());
        days.Select(d => d.Date).Should().Equal(first, first.AddDays(7), first.AddDays(21));
        days[2].OrderCutoffDate.Should().Be(first.AddDays(19), "each week closes the same number of days ahead");
        days[2].Items.Should().ContainSingle().Which.ProductId.Should().Be(rollId);
    }

    [Test]
    public async Task ADayOffCannotBeOpened()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500, schedule: false);
        DateOnly day = Today.AddDays(10);
        await factory.WithDbAsync(async db =>
        {
            db.BlockedDates.Add(new BlockedDate { Date = day });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage response = await owner.PostFormAsync(Wizard, Form(day, rollId));

        (await response.Content.ReadAsStringAsync()).Should().Contain("is a day off");
        (await factory.QueryDbAsync(db => db.PickupDays.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task ADateWithPaidOrdersKeepsItsDay()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500, schedule: false);
        DateOnly day = Today.AddDays(10);
        int id = await AddDateAsync(factory, day, rollId);
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(new Order { CustomerId = "guest:1", PickupDate = day, PaymentStatus = PaymentStatuses.Paid });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Dictionary<string, string> form = Form(day.AddDays(1), rollId);
        form["Input.Id"] = id.ToString();

        using HttpResponseMessage moved = await owner.PostFormAsync($"{Wizard}/{id}", form);
        (await moved.Content.ReadAsStringAsync()).Should().Contain("1 paid order is already booked");

        form["Input.Date"] = day.ToString("yyyy-MM-dd");
        form["Input.Instructions"] = "Back door";
        (await owner.PostFormAsync($"{Wizard}/{id}", form)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        PickupDay saved = await factory.QueryDbAsync(db => db.PickupDays.SingleAsync());
        (saved.Date, saved.Instructions).Should().Be((day, "Back door"));
    }

    [Test]
    public async Task ABakeNeedsOnlyItsMainPhotoToJoinADate()
    {
        using var factory = new StoreFactory();
        int bare = await factory.SeedProductAsync("Custom Roll", 500, schedule: false, hasPhotos: false);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string newDate = await owner.GetStringAsync(Wizard);
        newDate.Should().Contain("It needs a photo first");
        SelectedIn(newDate, 0).Should().BeEmpty();

        using HttpResponseMessage refused = await owner.PostFormAsync(Wizard, Form(Today.AddDays(10), bare));
        (await refused.Content.ReadAsStringAsync()).Should().Contain("Custom Roll needs a photo before");
        (await factory.QueryDbAsync(db => db.PickupDays.CountAsync())).Should().Be(0);

        await factory.WithDbAsync(db => db.Products.ExecuteUpdateAsync(p => p.SetProperty(x => x.ImagePath, "roll.png")));
        (await owner.PostFormAsync(Wizard, Form(Today.AddDays(10), bare))).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.PickupDayItems.SingleAsync())).ProductId.Should().Be(bare);
    }

    [TestCase("Base", true)]
    [TestCase("12 Elm Road, Testham, IP1 1AA", false)]
    public async Task APlaceWithoutAPostcodeSavesButWarnsAboutTheMapLink(string place, bool warned)
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Classic Roll", 500, schedule: false);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Dictionary<string, string> form = Form(Today.AddDays(10), rollId);
        form["Input.Location"] = place;

        (await owner.PostFormAsync(Wizard, form)).StatusCode.Should().Be(HttpStatusCode.Redirect);

        PickupDay saved = await factory.QueryDbAsync(db => db.PickupDays.SingleAsync());
        saved.Location.Should().Be(place);
        string warning = Regex.Match(await owner.GetStringAsync($"{Wizard}/{saved.Id}"), "<span[^>]*data-address-warning[^>]*>").Value;
        warning.Contains(" hidden").Should().Be(!warned);
    }

    private static Dictionary<string, string> Form(DateOnly date, int productId) => new()
    {
        ["Input.Date"] = date.ToString("yyyy-MM-dd"),
        ["Input.StartTime"] = "09:00",
        ["Input.EndTime"] = "12:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
        ["Input.IsPublished"] = "true",
        ["Input.SendAnnouncement"] = "false",
        ["Input.Products[0].ProductId"] = productId.ToString(),
        ["Input.Products[0].Selected"] = "true"
    };

    private static List<int> SelectedIn(string page, params int[] rows) => rows
        .Where(row => Regex.IsMatch(page, $@"<input(?=[^>]*name=""Input\.Products\[{row}\]\.Selected"")(?=[^>]*type=""checkbox"")(?=[^>]*\schecked)[^>]*>"))
        .Select(row => int.Parse(Regex.Match(page, $@"name=""Input\.Products\[{row}\]\.ProductId"" value=""(\d+)""").Groups[1].Value))
        .ToList();

    private static async Task<int> AddDateAsync(StoreFactory factory, DateOnly date, int productId)
    {
        var day = new PickupDay
        {
            Date = date,
            PickupWindow = "9:00 AM – 12:00 PM",
            MaxTotalRolls = 48,
            IsPublished = true,
            CreatedAt = DateTimeOffset.UtcNow,
            Items = [new PickupDayItem { ProductId = productId, StockLimit = 30, SalePriceCents = 400 }]
        };
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(day);
            await db.SaveChangesAsync();
        });
        return day.Id;
    }
}
