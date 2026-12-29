using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

[Category("Integration")]
public class SeasonTests
{
    private const string OwnerBanner = "Homemade cinnamon rolls made to order";
    private static readonly DateOnly InHalloween = new(2027, 10, 16);
    private static readonly DateOnly AfterHalloween = new(2027, 11, 1);

    [Test]
    public async Task BannerOnlyPromisesSeasonalBakesWhenThereAreSome()
    {
        using StoreFactory factory = On(2027, 10, 8);
        HttpClient guest = factory.CreateBrowser();
        (await guest.GetStringAsync("/")).Should()
            .Contain("Happy Halloween")
            .And.Contain("Requests welcome")
            .And.NotContain("Seasonal bakes available now")
            .And.NotContain(OwnerBanner);

        // Being in the catalog isn't enough: customers must be able to order it for a date.
        int pumpkin = await AddBakeAsync(factory, "Pumpkin Roll", "halloween");
        (await guest.GetStringAsync("/")).Should().NotContain("Seasonal bakes available now");

        await AddDateAsync(factory, InHalloween, pumpkin);
        (await guest.GetStringAsync("/")).Should()
            .Contain("Seasonal bakes available now")
            .And.Contain("/Catalog?date=2027-10-16");

        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(d => d.SetProperty(x => x.OrderCutoffDate, new DateOnly(2027, 10, 7))));
        (await guest.GetStringAsync("/")).Should().NotContain("Seasonal bakes available now");
    }

    [Test]
    public async Task EditingADateKeepsTheBakesAlreadyOnItWhateverTheirSeason()
    {
        using StoreFactory factory = On(2027, 10, 8);
        int pumpkin = await AddBakeAsync(factory, "Pumpkin Roll", "halloween");
        int turkey = await AddBakeAsync(factory, "Turkey Roll", "christmas");
        int day = await AddDateAsync(factory, AfterHalloween, pumpkin);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string page = $"/Owner/PickupDateWizard?id={day}";
        (await owner.GetStringAsync(page)).Should().Contain("data-saved=\"2027-11-01\"").And.Contain("data-on-lineup=\"true\"");

        (await SaveAsync(AfterHalloween, pumpkin)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.PickupDayItems.SingleAsync())).ProductId.Should().Be(pumpkin);

        (await SaveAsync(AfterHalloween.AddDays(1), turkey)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.PickupDayItems.SingleAsync())).ProductId.Should().Be(turkey);

        Task<HttpResponseMessage> SaveAsync(DateOnly date, int bake) => owner.PostFormAsync(
            page,
            new Dictionary<string, string>
            {
                ["Input.Id"] = day.ToString(), ["Input.Date"] = date.ToString("yyyy-MM-dd"), ["Input.StartTime"] = "09:00", ["Input.EndTime"] = "12:00",
                ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door", ["Input.IsPublished"] = "true",
                ["Input.Products[0].ProductId"] = bake.ToString(), ["Input.Products[0].Selected"] = "true"
            });
    }

    [Test]
    public async Task OutOfSeasonTheOwnersBannerShowsAndThereIsNoEffect()
    {
        using StoreFactory factory = On(2027, 11, 2);

        (await factory.CreateBrowser().GetStringAsync("/")).Should()
            .Contain(OwnerBanner)
            .And.NotContain("id=\"season-scene\"");
    }

    [Test]
    public async Task TheStoreTimeZoneDecidesWhenASeasonStarts()
    {
        // 23:30 UTC on September 30 is already October 1 in London, the store's time zone.
        using var factory = new StoreFactory(clock: new TestClock(new DateTimeOffset(2027, 9, 30, 23, 30, 0, TimeSpan.Zero)));

        (await factory.CreateBrowser().GetStringAsync("/")).Should().Contain("Happy Halloween");
    }

    [Test]
    public async Task StorefrontShowsTheSeasonsBorderAndOnlyTheHomepageMoves()
    {
        using StoreFactory factory = On(2027, 10, 8);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string border = "/img/seasons/halloween.svg";
        const string scene = "id=\"season-scene\"";

        HttpClient visitor = factory.CreateBrowser();
        (await visitor.GetStringAsync("/")).Should().Contain(border).And.Contain(scene).And.Contain("data-effect-name=\"bats\"");
        foreach (string page in new[] { "/Catalog", "/About", "/Contact" })
        {
            (await visitor.GetStringAsync(page)).Should().Contain(border).And.NotContain(scene);
        }

        (await owner.GetStringAsync("/Owner/Seasons")).Should().NotContain(border).And.NotContain("Happy Halloween");
    }

    [Test]
    public async Task PaymentPageStaysPlain()
    {
        using StoreFactory factory = On(2027, 10, 8);
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("customer@example.com", fullName: "Cam Customer");
        var order = new Order { PickupDate = InHalloween, PaymentStatus = PaymentStatuses.Pending, CreatedAt = new DateTimeOffset(2027, 10, 8, 12, 0, 0, TimeSpan.Zero), };
        await factory.WithDbAsync(async db =>
        {
            order.CustomerId = (await db.Users.SingleAsync(u => u.Email == "customer@example.com")).Id;
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        });

        (await customer.GetStringAsync($"/Checkout?orderId={order.Id}")).Should()
            .Contain("id=\"nav\"")
            .And.NotContain("/img/seasons/")
            .And.NotContain("id=\"season-scene\"");
    }

    [Test]
    public async Task OnlyTheOwnerCanPreviewASeason()
    {
        using StoreFactory factory = On(2027, 11, 2);

        (await (await factory.CreateOwnerBrowserAsync()).GetStringAsync("/?season=christmas")).Should()
            .Contain("Merry Christmas")
            .And.Contain("data-effect-name=\"snow\"")
            .And.NotContain("data-inline-field=\"AnnouncementBar\"", "the season's text is not the owner's banner text");
        (await factory.CreateBrowser().GetStringAsync("/?season=christmas")).Should().NotContain("Merry Christmas");
    }

    [Test]
    public async Task PreviewBarFlipsThroughTheSeasonsAndGoesBack()
    {
        using StoreFactory factory = On(2027, 11, 2);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string bar = "aria-label=\"Trying out a season\"";

        (await owner.GetStringAsync("/About?season=christmas")).Should()
            .Contain(bar)
            .And.Contain("href=\"/About?season=thanksgiving\"")
            .And.Contain("href=\"/About?season=new-years\"", "the list starts over after the last season")
            .And.Contain("href=\"/Owner/Season?key=christmas\"");
        (await owner.GetStringAsync("/About")).Should().NotContain(bar);
        (await factory.CreateBrowser().GetStringAsync("/About?season=christmas")).Should().NotContain(bar);
    }

    [Test]
    public async Task OwnerTurnsOneSeasonOrAllOfThemOff()
    {
        using StoreFactory factory = On(2027, 10, 8);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        WebUtility.HtmlDecode(await owner.GetStringAsync("/Owner/Seasons")).Should().Contain("Oct 1 – Oct 31, 2027");

        await owner.PostFormAsync("/Owner/Season?key=halloween", new Dictionary<string, string>(), "/Owner/Season?key=halloween&handler=Save");
        (await factory.CreateBrowser().GetStringAsync("/")).Should().Contain(OwnerBanner);

        await owner.PostFormAsync("/Owner/Season?key=halloween", new Dictionary<string, string> { ["Input.LookOn"] = "true" }, "/Owner/Season?key=halloween&handler=Save");
        (await factory.CreateBrowser().GetStringAsync("/")).Should().Contain("Happy Halloween");

        await owner.PostFormAsync("/Owner/Seasons", new Dictionary<string, string> { ["enabled"] = "false" });
        (await factory.CreateBrowser().GetStringAsync("/")).Should().Contain(OwnerBanner).And.NotContain("id=\"season-scene\"");
    }

    [Test]
    public async Task OutOfSeasonABakeSellsLikeAnyOtherOnTheDatesTheOwnerPutItOn()
    {
        using StoreFactory factory = On(2027, 10, 8);
        int classic = await AddBakeAsync(factory, "Classic Roll");
        int pumpkin = await AddBakeAsync(factory, "Pumpkin Roll", "halloween");
        await AddBakeAsync(factory, "Peppermint Roll", "christmas");
        await factory.WithDbAsync(async db =>
        {
            foreach (DateOnly date in new[] { InHalloween, AfterHalloween })
            {
                db.PickupDays.Add(new PickupDay
                {
                    Date = date,
                    IsPublished = true,
                    Items = new[] { classic, pumpkin }.Select(id => new PickupDayItem { ProductId = id, }).ToList()
                });
            }

            await db.SaveChangesAsync();
        });

        HttpClient guest = factory.CreateBrowser();
        (await guest.GetStringAsync("/")).Should().Contain("Pumpkin Roll").And.NotContain("Peppermint Roll");
        foreach (string page in new[] { "/", "/Catalog?date=" + InHalloween.ToString("yyyy-MM-dd"), "/CustomRequest" })
        {
            string html = WebUtility.HtmlDecode(await guest.GetStringAsync(page));
            html.Should().Contain("Classic Roll");
            html.Split("Seasonal · Halloween").Should().HaveCount(2, "only the pumpkin roll is seasonal on {0}", page);
        }

        using IServiceScope scope = factory.Services.CreateScope();
        var schedule = scope.ServiceProvider.GetRequiredService<PickupScheduleService>();
        List<PickupDaySnapshot> days = await schedule.GetUpcomingPickupDaysAsync();
        days.Select(d => string.Join(", ", d.Items.Select(i => i.Product.Name)))
            .Should().Equal("Classic Roll, Pumpkin Roll", "Classic Roll, Pumpkin Roll");
        (await guest.GetStringAsync("/Catalog?date=" + AfterHalloween.ToString("yyyy-MM-dd"))).Should().Contain("Pumpkin Roll").And.NotContain("Seasonal ·");
        (await guest.GetStringAsync("/CustomRequest")).Should().NotContain("Peppermint Roll", "it is on no date and out of season");

        var orders = scope.ServiceProvider.GetRequiredService<PickupOrders>();
        var cart = new Dictionary<int, int> { [pumpkin] = 1, };
        (await orders.CreateAsync("customer", InHalloween, cart)).Items.Should().ContainSingle();
        (await orders.CreateAsync("another customer", AfterHalloween, cart)).Items.Should().ContainSingle();
    }

    [Test]
    public async Task OwnerTicksSeasonsForABake()
    {
        using StoreFactory factory = On(2027, 10, 8);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string editor = "/Owner/ProductEdit";
        WebUtility.HtmlDecode(await owner.GetStringAsync(editor)).Should().Contain("value=\"halloween\"").And.Contain("Oct 1 – Oct 31, 2027");

        await owner.PostFormAsync(
            editor,
            new Dictionary<string, string>
            {
                ["Input.Name"] = "Pumpkin Roll", ["Input.Price"] = "5.00", ["Input.MinimumQuantity"] = "1",
                ["Input.IsArchived"] = "false", ["Input.SeasonKeys[0]"] = "thanksgiving", ["Input.SeasonKeys[1]"] = "halloween",
                ["Input.SeasonKeys[2]"] = "not-a-season"
            });
        Product saved = await factory.QueryDbAsync(db => db.Products.SingleAsync());
        saved.SeasonKeys.Should().Equal("halloween", "thanksgiving");

        (await owner.GetStringAsync($"{editor}?id={saved.Id}")).Should()
            .MatchRegex("value=\"halloween\"[^>]*checked")
            .And.NotMatchRegex("value=\"christmas\"[^>]*checked");
    }

    [Test]
    public async Task WeeklyRepeatsDropABakeWhoseSeasonEndsButKeepOneAddedOutOfSeason()
    {
        using StoreFactory factory = On(2027, 10, 8);
        int pumpkin = await AddBakeAsync(factory, "Pumpkin Roll", "halloween");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        DateOnly lastInSeason = AfterHalloween.AddDays(-7);
        (await ScheduleAsync(lastInSeason)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.PickupDays.SingleAsync())).Date.Should().Be(lastInSeason);

        (await ScheduleAsync(AfterHalloween)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.PickupDays.Where(d => d.Date > lastInSeason && d.Items.Any()).CountAsync())).Should().Be(2);

        Task<HttpResponseMessage> ScheduleAsync(DateOnly date) => owner.PostFormAsync(
            "/Owner/PickupDateWizard",
            new Dictionary<string, string>
            {
                ["Input.Date"] = date.ToString("yyyy-MM-dd"), ["Input.StartTime"] = "09:00", ["Input.EndTime"] = "12:00", ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Side door",
                ["Input.IsPublished"] = "true", ["Input.WeeksInARow"] = "2", ["Input.Products[0].ProductId"] = pumpkin.ToString(),
                ["Input.Products[0].Selected"] = "true"
            });
    }

    [Test]
    public async Task ASeasonArchivesItsBakesAndBringsThemBackButTheOwnersChoiceStays()
    {
        var clock = new TestClock(new DateTimeOffset(2027, 10, 31, 12, 0, 0, TimeSpan.Zero));
        using var factory = new StoreFactory(clock: clock);
        int id = await AddBakeAsync(factory, "Pumpkin Roll", "halloween");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await IsShownAsync()).Should().BeTrue();

        await GoToAsync(2027, 11, 1);
        (await IsShownAsync()).Should().BeFalse("the season ended");
        (await owner.GetStringAsync("/Owner/Products")).Should().Contain(">Archived<");

        await owner.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Toggle&id={id}");
        await GoToAsync(2027, 11, 5);
        (await IsShownAsync()).Should().BeTrue("the owner brought it back");

        await owner.PostEmptyFormAsync("/Owner/Products", $"/Owner/Products?handler=Toggle&id={id}");
        await GoToAsync(2028, 10, 1);
        (await IsShownAsync()).Should().BeTrue("its season is on again");

        async Task<bool> IsShownAsync() => (await factory.CreateBrowser().GetStringAsync("/CustomRequest")).Contains("Pumpkin Roll");

        async Task GoToAsync(int year, int month, int day)
        {
            clock.Now = new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero);
            using IServiceScope scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<SeasonArchive>().FollowAsync();
        }
    }

    [Test]
    public async Task TheOwnerChangesASeasonsDatesAndItsBakesFollow()
    {
        using StoreFactory factory = On(2027, 11, 2);
        await AddBakeAsync(factory, "Pumpkin Roll", "halloween");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        HttpClient guest = factory.CreateBrowser();
        const string page = "/Owner/Season?key=christmas";
        (await guest.GetStringAsync("/CustomRequest")).Should().NotContain("Pumpkin Roll");

        // The next run is in 2028 by now, so this makes it end on November 3 every year.
        (await SaveAsync("halloween", "2028-10-01", "2028-11-03")).Should().Contain("Fourth of July").And.Contain("Halloween saved");
        (await guest.GetStringAsync("/CustomRequest")).Should().Contain("Pumpkin Roll");
        (await guest.GetStringAsync("/")).Should().Contain("Happy Halloween");

        (await SaveAsync("christmas", "2027-11-20", "2027-12-26")).Should().Contain("Thanksgiving is on then");
        (await SaveAsync("christmas", "2027-12-26", "2027-12-01")).Should().Contain("must be on or after the first day");
        (await SaveAsync("christmas", "2029-12-01", "2029-12-26")).Should().Contain("Choose dates closer to");
        (await owner.GetStringAsync(page)).Should().Contain("2027-11-26");

        async Task<string> SaveAsync(string key, string first, string last)
        {
            string at = $"/Owner/Season?key={key}";
            HttpResponseMessage answer = await owner.PostFormAsync(at, new Dictionary<string, string> { ["Input.LookOn"] = "true", ["Input.FirstDay"] = first, ["Input.LastDay"] = last }, at + "&handler=Save");
            return WebUtility.HtmlDecode(answer.StatusCode == HttpStatusCode.Redirect ? await owner.GetStringAsync("/Owner/Seasons") : await answer.Content.ReadAsStringAsync());
        }
    }

    private static StoreFactory On(int year, int month, int day) =>
        new(clock: new TestClock(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero)));

    private static async Task<int> AddDateAsync(StoreFactory factory, DateOnly date, int bake)
    {
        var day = new PickupDay { Date = date, IsPublished = true, Location = "Front gate", Instructions = "Side door", Items = [new PickupDayItem { ProductId = bake }] };
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(day);
            await db.SaveChangesAsync();
        });
        return day.Id;
    }

    private static async Task<int> AddBakeAsync(StoreFactory factory, string name, params string[] seasonKeys)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        DateOnly today = scope.ServiceProvider.GetRequiredService<StoreCalendar>().Today;
        var bake = new Product { Name = name, PriceCents = 500, IsAvailable = true, SeasonKeys = [.. seasonKeys], ImagePath = "roll.png", TopDownImagePath = "above.png", };
        await factory.WithDbAsync(async db =>
        {
            db.Products.Add(bake);
            bake.FollowSeason(SeasonCalendar.Usual, today);
            await db.SaveChangesAsync();
        });
        return bake.Id;
    }
}
