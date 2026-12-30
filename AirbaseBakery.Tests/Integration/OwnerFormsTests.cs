using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Owner")]
public class OwnerFormsTests
{
    [Test]
    public async Task NotificationsSayWhatTheOwnerGetsAndWhere()
    {
        using var off = new StoreFactory();
        HttpClient owner = await off.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/Owner/Notifications")).Should().Contain("Orders close for a pickup date").And.Contain("Email isn't set up yet");

        using var on = new StoreFactory(new Dictionary<string, string?>
        {
            ["Email:Provider"] = "Smtp", ["Email:Host"] = "localhost", ["Email:From"] = "shop@example.com", ["Email:Owner"] = "inbox@example.com"
        });
        owner = await on.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/Owner/Notifications")).Should().Contain("inbox@example.com").And.NotContain("Email isn't set up yet");
    }

    private const string Settings = "/Owner/Settings";
    private const string Emails = "/Owner/Emails";
    private const string Promos = "/Owner/Promos";

    private static async Task<string> PageAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task AMistakeInOneSettingsFormLeavesTheOthersAsSaved()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            StoreSettings? settings = await db.StoreSettings.FirstOrDefaultAsync();
            if (settings is null)
            {
                settings = new StoreSettings();
                db.StoreSettings.Add(settings);
            }

            settings.BasedLocation = "Saved Town";
            settings.CommonPickupLocation = "Saved Gate";
            settings.MaintenanceEnabled = true;
            settings.MaintenanceHeading = "Saved heading";
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string channelError = await PageAsync(await owner.PostFormAsync(
            Settings,
            new Dictionary<string, string> { ["NewChannel.ChannelType"] = ContactChannelTypes.Email, ["NewChannel.Value"] = "nope" },
            $"{Settings}?handler=AddChannel"));
        channelError.Should().Contain("Enter a valid email address.").And.Contain("value=\"nope\"")
            .And.Contain("value=\"Saved Town\"").And.Contain("value=\"Saved heading\"")
            .And.MatchRegex("<input[^>]*checked[^>]*id=\"maint-enabled\"|<input[^>]*id=\"maint-enabled\"[^>]*checked");

        string locationError = await PageAsync(await owner.PostFormAsync(
            Settings,
            new Dictionary<string, string> { ["Location.BasedLocation"] = "New Town", ["Location.TimeZoneId"] = "Europe/London" },
            $"{Settings}?handler=SaveLocation"));
        locationError.Should().Contain("value=\"New Town\"").And.Contain("value=\"Saved heading\"");
    }

    [Test]
    public async Task ALinkNeedsNoNameOrHttpsAndBuiltInContactsCanBeRemoved()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.PostFormAsync(
            Settings,
            new Dictionary<string, string>
            {
                ["NewChannel.ChannelType"] = ContactChannelTypes.Social,
                ["NewChannel.Platform"] = SocialPlatforms.Instagram,
                ["NewChannel.Value"] = "instagram.com/bakery"
            },
            $"{Settings}?handler=AddChannel");

        ContactChannelConfig added = await factory.QueryDbAsync(db => db.ContactChannels.OrderByDescending(c => c.SortOrder).FirstAsync());
        added.Name.Should().Be(SocialPlatforms.Instagram);
        added.Value.Should().Be("https://instagram.com/bakery");

        using var fresh = new StoreFactory();
        owner = await fresh.CreateOwnerBrowserAsync();
        for (int i = 0; i < 10; i++)
        {
            await owner.PostEmptyFormAsync(Settings, $"{Settings}?handler=DeleteChannel&position=0");
        }

        (await fresh.QueryDbAsync(db => db.ContactChannels.CountAsync())).Should().Be(1, "the last one stays");
    }

    [TestCase("javascript:alert(1)")]
    [TestCase("http://example.com")]
    [TestCase("https://user@example.com")]
    public async Task UnsafeLinksAreRefused(string link)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await PageAsync(await owner.PostFormAsync(
            Settings,
            new Dictionary<string, string> { ["NewChannel.ChannelType"] = ContactChannelTypes.Social, ["NewChannel.Value"] = link },
            $"{Settings}?handler=AddChannel"));

        (await factory.QueryDbAsync(db => db.ContactChannels.AnyAsync(c => c.Value.Contains(link)))).Should().BeFalse();
    }

    [Test]
    public async Task ATestEmailKeepsWhatTheOwnerWroteAndTheirPhoto()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await PageAsync(await owner.PostMultipartAsync(
            Emails,
            new Dictionary<string, string>
            {
                ["Compose.Audience"] = CampaignAudiences.Subscribers,
                ["Compose.Words.Subject"] = "My own subject",
                ["Compose.Words.Headline"] = "My own heading",
                ["Compose.Words.Body"] = "My own words.",
                ["Compose.CtaLabel"] = "My button",
                ["Compose.TestRecipient"] = "me@example.com"
            },
            ("Compose.UploadedHeroImage", await TestIcons.PngAsync(), "rolls.png"),
            $"{Emails}?handler=SendTest"));

        email.Sent.Should().ContainSingle().Which.To.Should().Be("me@example.com");
        page.Should().Contain("value=\"My own subject\"").And.Contain("value=\"My own heading\"")
            .And.Contain("My own words.").And.Contain("value=\"My button\"").And.Contain("value=\"me@example.com\"")
            .And.MatchRegex("value=\"[a-f0-9]{32}\\.webp\"");
    }

    [Test]
    public async Task AWrongSubscriberAddressLeavesTheEmailReadyToWrite()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await PageAsync(await owner.PostFormAsync(
            Emails,
            new Dictionary<string, string> { ["NewSubscriber.Email"] = "nope" },
            $"{Emails}?handler=AddSubscriber"));

        page.Should().Contain("Thank you for being part of our Airbase Bakery family!").And.Contain("value=\"nope\"");
        (await factory.QueryDbAsync(db => db.PickupSubscribers.AnyAsync())).Should().BeFalse();
    }

    [TestCase("0.5", null)]
    [TestCase("12.5", null)]
    [TestCase("101", null)]
    [TestCase("10", "2020-01-01")]
    public async Task PromosRefuseBadPercentagesAndPastDates(string value, string? expires)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await PageAsync(await owner.PostFormAsync(
            Promos,
            new Dictionary<string, string>
            {
                ["Input.Code"] = "ROLLS", ["Input.DiscountType"] = "percent", ["Input.Value"] = value,
                ["Input.When"] = "dates", ["Input.ExpiresOn"] = expires ?? string.Empty
            },
            $"{Promos}?handler=Create"));

        page.Should().Contain(expires is null ? "Enter a whole number from 1 to 100." : "That day has passed.");
        (await factory.QueryDbAsync(db => db.PromoCodes.AnyAsync())).Should().BeFalse();
    }

    [Test]
    public async Task FinishedPromosAreNotShownAsActive()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.AddRange(
                new PromoCode { Code = "OLD", PercentOff = 10, ExpiresOn = new DateOnly(2020, 1, 1) },
                new PromoCode { Code = "GONE", PercentOff = 10, MaxUses = 2, TimesUsed = 2 });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync(Promos);

        page.Should().Contain(">Ended</span>").And.Contain(">Used up</span>").And.NotContain(">Active</span>");
    }
}
