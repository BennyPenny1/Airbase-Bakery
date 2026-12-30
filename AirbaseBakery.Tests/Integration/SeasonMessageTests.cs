using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

/// <summary>One season's page, and the message that goes out when the season starts.</summary>
[Category("Integration")]
public class SeasonMessageTests
{
    private const string Page = "/Owner/Season?key=christmas";
    private static readonly DateTimeOffset FirstMorning = new(2026, 11, 27, 18, 0, 0, TimeSpan.Zero);

    private readonly FakeEmail email = new();
    private TestClock clock = null!;
    private StoreFactory shop = null!;
    private HttpClient owner = null!;

    [SetUp]
    public async Task SetUp()
    {
        clock = new TestClock(new DateTimeOffset(2026, 11, 20, 18, 0, 0, TimeSpan.Zero));
        shop = new StoreFactory(FakeStripe.Settings(), emailDelivery: email, clock: clock);
        await shop.CreateBrowser().RegisterAsync("kim@example.com");
        owner = await shop.CreateOwnerBrowserAsync();
        email.Sent.Clear();
    }

    [TearDown]
    public void TearDown() => shop.Dispose();

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    private static Dictionary<string, string> Form(bool message = true, bool discount = true)
    {
        var form = new Dictionary<string, string> { ["Input.LookOn"] = "true", ["Input.Words.Subject"] = "Merry Christmas from Airbase Bakery", ["Input.Words.Body"] = "Merry Christmas, everyone!" };
        if (message)
        {
            form["Input.MessageOn"] = "true";
        }

        if (discount)
        {
            form["Input.HasDiscount"] = "true";
            form["Input.DiscountType"] = "percent";
            form["Input.Value"] = "15";
            form["Input.Code"] = "christmas15";
        }

        return form;
    }

    private async Task<string> PostAsync(Dictionary<string, string> form, string handler = "Save") =>
        Text(await (await owner.PostFormAsync(Page, form, Page + "&handler=" + handler)).Content.ReadAsStringAsync());

    private Task OpenADateAsync() => shop.WithDbAsync(async db =>
    {
        var bake = new Product { Name = "Classic Roll", PriceCents = 500, IsAvailable = true, ImagePath = "roll.png" };
        db.PickupDays.Add(new PickupDay { Date = new DateOnly(2026, 12, 12), IsPublished = true, Items = [new PickupDayItem { Product = bake }] });
        await db.SaveChangesAsync();
    });

    private async Task TimerAsync()
    {
        using IServiceScope scope = shop.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SeasonMessages>().SendDueAsync("https://shop.example");
    }

    [Test]
    public async Task HerOwnHeadingIsTheBigOneAndBlankGoesBackToTheGreeting()
    {
        Dictionary<string, string> form = Form(discount: false);
        form["Input.Words.Headline"] = "Ho ho ho & hello";
        (await PostAsync(form, "Preview")).Should().Contain("Ho ho ho").And.Contain("\"phoneTitle\":\"Ho ho ho");
        await PostAsync(form);
        (await shop.QueryDbAsync(db => db.SeasonMessages.SingleAsync())).Headline.Should().Be("Ho ho ho & hello");
        (await owner.GetStringAsync(Page)).Should().Contain("value=\"Ho ho ho &amp; hello\"");

        await OpenADateAsync();
        clock.Now = new DateTimeOffset(2026, 11, 28, 18, 0, 0, TimeSpan.Zero);
        await TimerAsync();
        email.Sent.Single(m => m.To == "kim@example.com").Html.Should().Contain("Ho ho ho &amp; hello");

        form["Input.Words.Headline"] = " ";
        await PostAsync(form);
        (await shop.QueryDbAsync(db => db.SeasonMessages.SingleAsync())).Headline.Should().BeNull();
    }

    [Test]
    public async Task SendAnywayWaitsWhenNobodyWouldGetIt()
    {
        await shop.WithDbAsync(db => db.PickupSubscribers.ExecuteDeleteAsync());
        clock.Now = new DateTimeOffset(2026, 11, 28, 18, 0, 0, TimeSpan.Zero);
        await PostAsync(Form(discount: false));

        await PostAsync(Form(discount: false), "SendAnyway");
        Text(await owner.GetStringAsync(Page)).Should().Contain("the message wasn't sent");
        (await shop.QueryDbAsync(db => db.SeasonMessages.SingleAsync())).SentForRun.Should().BeNull("it can still go out");
    }

    [Test]
    public async Task ItsPhoneWordsAreKeptAndCanGoBackToTheUsualOnes()
    {
        Dictionary<string, string> form = Form();
        (form["Input.Words.PhoneTitle"], form["Input.Words.PhoneText"]) = ("Ho ho", "");
        await PostAsync(form);
        SeasonMessage saved = await shop.QueryDbAsync(db => db.SeasonMessages.SingleAsync());
        (saved.PhoneTitle, saved.PhoneText, saved.AlsoPhones).Should().Be(("Ho ho", null, false), "a season is only emailed until she turns phones on");

        (form["Input.Words.PhoneTitle"], form["Input.Words.AlsoPhones"]) = (" ", "true");
        await PostAsync(form);
        saved = await shop.QueryDbAsync(db => db.SeasonMessages.SingleAsync());
        (saved.PhoneTitle, saved.AlsoPhones).Should().Be((null, true));
    }

    private IEnumerable<string> Subjects => email.Sent.Where(m => m.To == "kim@example.com").Select(m => m.Subject);

    [Test]
    public async Task EveryMessageStartsOff()
    {
        await OpenADateAsync();
        clock.Now = FirstMorning;
        await TimerAsync();
        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task ChangingTheDatesDoesNotSendItsMessageAgain()
    {
        await OpenADateAsync();
        await PostAsync(Form());
        clock.Now = FirstMorning;
        await TimerAsync();
        Subjects.Should().ContainSingle();

        Dictionary<string, string> form = Form();
        (form["Input.FirstDay"], form["Input.LastDay"]) = ("2026-11-27", "2026-12-20");
        await PostAsync(form);
        (form["Input.FirstDay"], clock.Now) = ("2026-11-28", FirstMorning.AddDays(1));
        await PostAsync(form);
        await TimerAsync();

        Subjects.Should().ContainSingle("it is still the same season");
        (await shop.QueryDbAsync(db => db.PromoCodes.SingleAsync())).ExpiresOn.Should().Be(new DateOnly(2026, 12, 20), "the discount lasts as long as the season");
    }

    [Test]
    public async Task OnlyTurningItOnSendsItAndOnlyOnceASeason()
    {
        await OpenADateAsync();
        clock.Now = FirstMorning.AddDays(1);
        owner = await shop.CreateOwnerBrowserAsync();
        email.Sent.Clear();

        await PostAsync(Form(message: false));
        Subjects.Should().BeEmpty("it is off");
        (await owner.GetStringAsync(Page)).Should().Contain("data-sends-now=\"true\"", "turning it on asks first");

        await PostAsync(Form());
        Subjects.Should().ContainSingle("it was turned on");
        (await owner.GetStringAsync(Page)).Should().NotContain("data-sends-now=\"true\"");

        await PostAsync(Edited());
        await PostAsync(Form(message: false));
        await PostAsync(Edited());
        await TimerAsync();
        Subjects.Should().ContainSingle("this season's has gone out");
    }

    [Test]
    public async Task ChangingItsWordsNeverSendsIt()
    {
        await OpenADateAsync();
        await PostAsync(Form());
        await PostAsync(Edited());
        email.Sent.Should().BeEmpty("the season hasn't started");

        clock.Now = new DateTimeOffset(2026, 11, 27, 6, 0, 0, TimeSpan.Zero);
        owner = await shop.CreateOwnerBrowserAsync();
        email.Sent.Clear();
        (await owner.GetStringAsync(Page)).Should().NotContain("data-sends-now=\"true\"");
        await PostAsync(Edited());
        email.Sent.Should().BeEmpty("it was on already, so it waits for the morning");

        clock.Now = FirstMorning;
        await TimerAsync();
        Subjects.Should().Equal("Fixed a typo");
    }

    [Test]
    public async Task StartingTheSeasonTodaySendsItOnce()
    {
        await OpenADateAsync();
        Dictionary<string, string> form = Form();
        (form["Input.FirstDay"], form["Input.LastDay"]) = ("2026-12-05", "2026-12-26");
        await PostAsync(form);
        clock.Now = FirstMorning.AddDays(1);
        owner = await shop.CreateOwnerBrowserAsync();
        email.Sent.Clear();
        await PostAsync(form);
        Subjects.Should().BeEmpty("it starts on December 5");

        form["Input.FirstDay"] = "2026-11-28";
        await PostAsync(form);
        await PostAsync(form);
        await TimerAsync();
        Subjects.Should().ContainSingle();
    }

    private static Dictionary<string, string> Edited() => new(Form()) { ["Input.Words.Subject"] = "Fixed a typo" };

    [Test]
    public async Task GoesOutOnceOnTheFirstMorningWithTheCode()
    {
        await OpenADateAsync();
        await PostAsync(Form());
        (await shop.QueryDbAsync(db => db.PromoCodes.SingleAsync())).Should().Match<PromoCode>(p =>
            p.Code == "CHRISTMAS15" && p.IsAnnounced && p.StartsOn == new DateOnly(2026, 11, 27) && p.ExpiresOn == new DateOnly(2026, 12, 26));
        Text(await owner.GetStringAsync("/Owner/Seasons")).Should().Contain("CHRISTMAS15").And.Contain("Goes out");
        await TimerAsync();
        clock.Now = new DateTimeOffset(2026, 11, 27, 6, 0, 0, TimeSpan.Zero);
        await TimerAsync();
        email.Sent.Should().BeEmpty("it isn't morning yet");

        clock.Now = FirstMorning;
        await TimerAsync();
        await TimerAsync();
        Subjects.Should().Equal("Merry Christmas from Airbase Bakery");
        email.Sent.First(m => m.To == "kim@example.com").Html.Should().Contain("CHRISTMAS15").And.Contain("/Unsubscribe?token=");
        (await shop.QueryDbAsync(db => db.EmailCampaigns.SingleAsync())).Should().Match<EmailCampaign>(c => c.SeasonKey == "christmas" && c.Audience == CampaignAudiences.Subscribers);
    }

    [Test]
    public async Task WaitsForAPickupDateAndThenGoes()
    {
        await PostAsync(Form(discount: false));
        clock.Now = FirstMorning;
        await TimerAsync();
        email.Sent.Should().BeEmpty("nothing can be ordered");
        owner = await shop.CreateOwnerBrowserAsync(); // signed out by now
        email.Sent.Clear();
        Text(await owner.GetStringAsync("/Owner/Seasons")).Should().Contain("Waiting for a pickup date");

        await OpenADateAsync();
        clock.Now = FirstMorning.AddDays(3);
        await TimerAsync();
        Subjects.Should().ContainSingle();
    }

    [Test]
    public async Task NeverGoesOnceTheSeasonIsOver()
    {
        await PostAsync(Form());
        clock.Now = new DateTimeOffset(2026, 12, 28, 18, 0, 0, TimeSpan.Zero);
        await OpenADateAsync();
        await TimerAsync();
        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task SendAnywayLeavesOutTheCodeAndLinksToCustomOrders()
    {
        clock.Now = FirstMorning;
        owner = await shop.CreateOwnerBrowserAsync();
        email.Sent.Clear();
        await PostAsync(Form(), "SendAnyway");
        email.Sent.Where(m => m.To == "kim@example.com").Should().ContainSingle().Which.Html.Should()
            .Contain("Merry Christmas, everyone!").And.Contain("/CustomRequest").And.NotContain("CHRISTMAS15");
    }

    [Test]
    public async Task UnsubscribedPeopleGetNothing()
    {
        await OpenADateAsync();
        await shop.WithDbAsync(async db =>
        {
            PickupSubscriber kim = await db.PickupSubscribers.SingleAsync(s => s.Email == "kim@example.com");
            (kim.IsSubscribed, kim.UnsubscribedAt) = (false, clock.Now);
            await db.SaveChangesAsync();
        });
        await PostAsync(Form());
        clock.Now = FirstMorning;
        await TimerAsync();
        Subjects.Should().BeEmpty();
    }

    [Test]
    public async Task SomeoneWhoSaidNoWhenRegisteringGetsNoOffers()
    {
        await OpenADateAsync();
        await shop.CreateBrowser().PostFormAsync("/Identity/Account/Register", new Dictionary<string, string>
        {
            ["Input.FullName"] = "Lee", ["Input.Email"] = "lee@example.com", ["Input.Password"] = "Password123!", ["Input.ConfirmPassword"] = "Password123!", ["Input.NotifyNewPickupDates"] = "false"
        });
        (await shop.QueryDbAsync(db => db.Users.AnyAsync(u => u.Email == "lee@example.com"))).Should().BeTrue();
        await shop.WithDbAsync(db => db.PickupSubscribers.Where(s => s.Email == "lee@example.com").ExecuteDeleteAsync()); // an account alone isn't a yes either
        await PostAsync(Form());
        clock.Now = FirstMorning;
        await TimerAsync();
        email.Sent.Should().Contain(m => m.To == "kim@example.com" && m.Html!.Contains("because you signed up for news and offers from Airbase Bakery")).And.NotContain(m => m.To == "lee@example.com" && m.Subject.Contains("Christmas"));
    }

    [Test]
    public async Task PreviewShowsWhatIsTypedWithoutSavingIt()
    {
        Dictionary<string, string> form = Form();
        (form["Input.FirstDay"], form["Input.LastDay"]) = ("2026-11-27", "2026-12-20");
        string shown = await PostAsync(form, "Preview");
        shown.Should().Contain("Valid through December 20", "the days on the page count").And.Contain("CHRISTMAS15").And.Contain("Merry Christmas, everyone!").And.Contain("/brand/season/christmas.png");
        (await shop.QueryDbAsync(db => db.PromoCodes.AnyAsync())).Should().BeFalse();
        (await shop.QueryDbAsync(db => db.SeasonMessages.AnyAsync())).Should().BeFalse();
    }

    [Test]
    public async Task EverySeasonHasAPictureForItsEmailAndAPage()
    {
        foreach (Season season in Seasons.All)
        {
            HttpResponseMessage picture = await shop.CreateBrowser().GetAsync($"/brand/season/{season.Key}.png");
            picture.Content.Headers.ContentType!.MediaType.Should().Be("image/png", season.Key);
            (await picture.Content.ReadAsByteArrayAsync()).Length.Should().BeGreaterThan(5000, season.Key);
            (await owner.GetAsync("/Owner/Season?key=" + season.Key)).StatusCode.Should().Be(HttpStatusCode.OK, season.Key);
        }

        (await owner.GetAsync("/Owner/Season?key=nope")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [TestCase("memorial-day")]
    [TestCase("veterans-day")]
    public void SolemnDaysAreNotHappy(string key) =>
        (Seasons.Find(key)!.Subject + Seasons.Find(key)!.Message).Should().NotContainEquivalentOf("happy");

    [Test]
    public async Task ACodeThatIsAnotherPromosIsRefused()
    {
        await shop.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode { Code = "CHRISTMAS15", PercentOff = 5, IsActive = true, CreatedAt = clock.Now });
            await db.SaveChangesAsync();
        });
        (await PostAsync(Form())).Should().Contain("CHRISTMAS15 is already another promo's code.");
        (await shop.QueryDbAsync(db => db.SeasonMessages.AnyAsync())).Should().BeFalse("nothing is saved when something is wrong");
    }
}
