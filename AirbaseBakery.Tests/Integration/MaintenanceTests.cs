using System.Globalization;
using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Maintenance")]
public class MaintenanceTests
{
    [TestCase("2096-12-25")]
    [TestCase("2096-12-25T00:00:00Z")]
    [TestCase("2096-12-25T23:30:00-08:00")]
    public async Task MaintenanceDisplaysTheReturnDateInTheServerTimeZone(string backDate)
    {
        using var enabled = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Maintenance:Enabled"] = "true",
                ["Maintenance:BackDate"] = backDate
            });
        HttpClient visitor = enabled.CreateBrowser();
        DateTime localDate = backDate.Length == 10
            ? new DateTime(2096, 12, 25)
            : DateTimeOffset.Parse(backDate, CultureInfo.InvariantCulture).LocalDateTime;
        string expectedDate = localDate.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
        (await visitor.ReadClosedSignAsync()).Should().Contain(expectedDate);
    }

    [Test]
    public async Task AReturnDateThatHasPassedIsNotPromised()
    {
        using var enabled = new StoreFactory(
            new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", ["Maintenance:BackDate"] = "2020-01-01", });

        (await enabled.CreateBrowser().ReadClosedSignAsync()).Should().NotContain("We reopen on").And.NotContain("TBD");
    }

    [Test]
    public async Task TheSiteOpensByItselfOnTheDayTheOwnerChose()
    {
        using var factory = new StoreFactory();
        Task CloseAsync(int days) => factory.WithDbAsync(async db =>
        {
            StoreSettings settings = await db.SettingsForEditAsync();
            (settings.MaintenanceEnabled, settings.MaintenanceBackDate) = (true, DateTime.UtcNow.Date.AddDays(days));
            await db.SaveChangesAsync();
        });

        await CloseAsync(2);
        (await factory.CreateBrowser().GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
        await CloseAsync(-1);
        (await factory.CreateBrowser().GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task WithTheDayUnknownTheSiteStaysClosedUntilTheOwnerOpensIt()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Task SaveAsync(string closed, string unknown) => owner.PostFormAsync("/Owner/Settings", new Dictionary<string, string>
        {
            ["Maintenance.Enabled"] = closed, ["Maintenance.DateUnknown"] = unknown
        }, "/Owner/Settings?handler=SaveMaintenance");

        await SaveAsync("true", "false");
        (await factory.CreateBrowser().GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK, "it needs a day or TBD");
        await SaveAsync("true", "true");
        (await factory.CreateBrowser().GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
        (await factory.CreateBrowser().ReadClosedSignAsync()).Should().Contain("TBD");
        await SaveAsync("false", "true");
        (await factory.CreateBrowser().GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task SearchEnginesAreToldTheShopIsClosedForNow()
    {
        using var factory = new StoreFactory();
        Task CloseAsync(DateTime? day) => factory.WithDbAsync(async db =>
        {
            StoreSettings settings = await db.SettingsForEditAsync();
            (settings.MaintenanceEnabled, settings.MaintenanceBackDate, settings.TimeZoneId) = (true, day, "America/New_York");
            await db.SaveChangesAsync();
        });

        await CloseAsync(new DateTime(2099, 1, 5));
        HttpClient visitor = factory.CreateBrowser();
        using (HttpResponseMessage sign = await visitor.GetAsync("/Maintenance"))
        {
            sign.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            sign.Headers.RetryAfter!.Date.Should().Be(new DateTimeOffset(2099, 1, 5, 5, 0, 0, TimeSpan.Zero), "it opens at midnight by the bakery's clock");
            (await sign.Content.ReadAsStringAsync()).Should().Contain("January 5, 2099", "people still see the sign");
        }

        (await visitor.GetStringAsync("/robots.txt")).Should().Contain("Sitemap:");
        (await visitor.GetStringAsync("/sitemap.xml")).Should().Contain("/Catalog</loc>");

        using var tap = new HttpRequestMessage(HttpMethod.Get, "/Catalog");
        tap.Headers.Add("HX-Request", "true");
        using (HttpResponseMessage moved = await visitor.SendAsync(tap))
        {
            moved.Headers.GetValues("HX-Redirect").Should().Equal("/Maintenance");
        }

        await CloseAsync(null);
        using HttpResponseMessage unknown = await factory.CreateBrowser().GetAsync("/Maintenance");
        unknown.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        unknown.Headers.RetryAfter.Should().BeNull("nobody knows the day");
    }

    [Test]
    public async Task DisabledMaintenanceLeavesTheStorefrontOpen()
    {
        using var disabled = new StoreFactory();
        HttpClient publicSite = disabled.CreateBrowser();
        (await publicSite.GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await publicSite.GetAsync("/Maintenance")).Location().Should().Be("/");
    }

    [Test]
    public async Task SignedInOwnerSeesTheRealSiteWhileVisitorsSeeMaintenance()
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.GetAsync("/edit-site");
        (await owner.GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.GetAsync("/Owner")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.CreateBrowser().GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
    }

    [Test]
    public async Task TheClosedSignLeadsTheOwnerToSignInAndTellsCustomersWhyTheyAreStillThere()
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", });
        const string signIn = "/Identity/Account/Login?returnUrl=%2FOwner", note = "Your account will be here when we reopen";
        await factory.WithDbAsync(async db =>
        {
            (await db.SettingsForEditAsync()).MaintenanceEnabled = false;
            await db.SaveChangesAsync();
        });
        await factory.CreateBrowser().RegisterAsync("customer@example.com");
        await factory.WithDbAsync(async db =>
        {
            (await db.SettingsForEditAsync()).MaintenanceEnabled = true;
            await db.SaveChangesAsync();
        });

        HttpClient customer = factory.CreateBrowser(), owner = factory.CreateBrowser();
        using HttpResponseMessage blocked = await customer.GetAsync("/Catalog");
        blocked.Location().Should().Be("/Maintenance");
        (blocked.Headers.CacheControl?.NoStore ?? false).Should().BeTrue();
        (await customer.ReadClosedSignAsync()).Should().Contain($"href=\"{signIn}\"").And.NotContain(note);

        foreach (string page in new[] { signIn, "/Identity/Account/ForgotPassword", "/Identity/Account/Lockout" })
        {
            (await customer.GetStringAsync(page)).Should().Contain("page--alone").And.NotContain("id=\"nav\"").And.NotContain("id=\"footer\"").And.NotContain("Create an account");
        }

        (await customer.GetStringAsync(signIn)).Should().NotContain("Forgot password?").And.NotContain("Keep me signed in");
        (await customer.PostFormAsync(signIn, new Dictionary<string, string> { ["Input.Email"] = "customer@example.com", ["Input.Password"] = StoreFactory.CustomerPassword }))
            .Location().Should().Be("/Owner");
        (await customer.GetAsync("/Owner")).Location().Should().Be("/Maintenance");
        (await customer.ReadClosedSignAsync()).Should().Contain(note);

        (await owner.PostFormAsync(signIn, new Dictionary<string, string> { ["Input.Email"] = StoreFactory.OwnerEmail, ["Input.Password"] = StoreFactory.OwnerPassword }))
            .Location().Should().Be("/Owner");
        (await owner.GetStringAsync("/Owner")).Should().Contain("id=\"nav\"").And.NotContain("page--alone");

        using var open = new StoreFactory();
        (await open.CreateBrowser().GetStringAsync(signIn)).Should().Contain("id=\"nav\"").And.Contain("id=\"footer\"")
            .And.Contain("Create an account").And.Contain("Forgot password?").And.Contain("Keep me signed in");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task APrivateLinkIsOnlyGoodForOneClosing(bool opensByItself)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync(), friend = factory.CreateBrowser();
        Task SaveAsync(string closed, string heading = "Closed") => owner.PostFormAsync("/Owner/Settings", new Dictionary<string, string>
        {
            ["Maintenance.Enabled"] = closed, ["Maintenance.DateUnknown"] = "true", ["Maintenance.Heading"] = heading
        }, "/Owner/Settings?handler=SaveMaintenance");
        Task MakeAsync() => owner.PostFormAsync("/Owner/Settings", [], "/Owner/Settings?handler=VisitorLink");
        Task<string?> TokenAsync() => factory.QueryDbAsync(db => db.StoreSettings.Select(s => s.VisitorPassToken).SingleOrDefaultAsync());

        await MakeAsync();
        (await TokenAsync()).Should().BeNull("there is no sign to skip");

        await SaveAsync("true");
        await MakeAsync();
        string link = "/welcome/" + await TokenAsync();
        await friend.GetAsync(link);
        await SaveAsync("true", "Still closed");
        (await friend.GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK, "changing the sign keeps the link");

        if (opensByItself)
        {
            await factory.WithDbAsync(async db =>
            {
                (await db.SettingsForEditAsync()).MaintenanceBackDate = DateTime.UtcNow.Date.AddDays(-1);
                await db.SaveChangesAsync();
            });
        }
        else
        {
            await SaveAsync("false");
        }

        (await factory.CreateBrowser().GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK, "the site is open");
        (await owner.GetStringAsync("/Owner/Settings")).Should().NotContain("/welcome/").And.Contain("disabled aria-describedby=\"visitor-link-off\"").And.Contain("Make a link</button>");

        await SaveAsync("true");
        (await friend.GetAsync("/Catalog")).Location().Should().Be("/Maintenance", "a new closing needs a new link");
        await friend.GetAsync(link);
        (await friend.GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
    }

    [Test]
    public async Task APrivateLinkSkipsTheClosedSignUntilTheOwnerMakesANewOne()
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string settings = "/Owner/Settings", change = "/Owner/Settings?handler=VisitorLink";
        async Task<string> MakeAsync()
        {
            await owner.PostFormAsync(settings, [], change);
            string token = (await factory.QueryDbAsync(db => db.StoreSettings.SingleAsync())).VisitorPassToken!;
            (await owner.GetStringAsync(settings)).Should().Contain($"/welcome/{token}\"");
            return "/welcome/" + token;
        }

        // Before there is a link, no address gets anyone in.
        HttpClient stranger = factory.CreateBrowser();
        (await stranger.GetAsync("/welcome/" + new string('0', 48))).Location().Should().Be("/");
        (await stranger.GetAsync("/welcome")).Location().Should().NotContain("Catalog");
        (await stranger.GetAsync("/Catalog")).Location().Should().Be("/Maintenance");

        string link = await MakeAsync();
        HttpClient friend = factory.CreateBrowser();
        (await friend.GetAsync(link)).Location().Should().Be("/");
        (await friend.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await friend.GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await friend.GetAsync("/Owner")).StatusCode.Should().Be(HttpStatusCode.Redirect, "it is not an owner's pass");

        (await stranger.GetAsync(link[..^1] + "x")).Location().Should().Be("/");
        (await stranger.GetAsync("/Catalog")).Location().Should().Be("/Maintenance");

        string newer = await MakeAsync();
        newer.Should().NotBe(link);
        (await friend.GetAsync("/Catalog")).Location().Should().Be("/Maintenance", "a new link replaces the old one");
        await friend.GetAsync(newer);
        (await friend.GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK);

        await MakeAsync(); // one she keeps to herself
        (await friend.GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
        (await friend.GetAsync(newer)).Location().Should().Be("/");
        (await friend.GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
    }

    [Test]
    public async Task OnlyTheOwnerCanMakeAPrivateLink()
    {
        using var factory = new StoreFactory();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("customer@example.com");
        (await customer.PostFormAsync("/Catalog", [], "/Owner/Settings?handler=VisitorLink"))
            .Location().Should().Contain("AccessDenied");
        PrivateLinks.Hide("/welcome/abc").Should().Be("/welcome/***", "the log must not hold the link");
    }

    [Test]
    public async Task StripeWebhookBypassesMaintenanceMode()
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", });
        HttpClient client = factory.CreateBrowser();

        using HttpResponseMessage response = await client.PostAsync(
            "/api/stripe/webhook",
            new StringContent("{}"));

        response.StatusCode.Should().NotBe(HttpStatusCode.Redirect);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}