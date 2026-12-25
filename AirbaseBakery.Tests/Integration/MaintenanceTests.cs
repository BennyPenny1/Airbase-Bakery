using System.Globalization;
using System.Net;
using AirbaseBakery.Tests.TestSupport;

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
        (await visitor.GetStringAsync("/Maintenance")).Should().Contain(expectedDate);
    }

    [Test]
    public async Task AReturnDateThatHasPassedIsNotPromised()
    {
        using var enabled = new StoreFactory(
            new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", ["Maintenance:BackDate"] = "2020-01-01", });

        (await enabled.CreateBrowser().GetStringAsync("/Maintenance")).Should().NotContain("We expect to reopen");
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
    public async Task MaintenanceCodeOpensTheStorefrontOnlyInTheBrowserThatEnteredIt()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Maintenance:Enabled"] = "true",
                ["Maintenance:OwnerAccessCode"] = "\uFEFF  test-maintenance-code\r\n"
            });
        HttpClient browser = factory.CreateBrowser();
        using HttpResponseMessage blocked = await browser.GetAsync("/Catalog");
        blocked.StatusCode.Should().Be(HttpStatusCode.Redirect);
        blocked.Location().Should().Be("/Maintenance");
        (blocked.Headers.CacheControl?.NoStore ?? false).Should().BeTrue();

        using HttpResponseMessage rejected = await browser.PostFormAsync(
            "/Maintenance",
            new Dictionary<string, string> { ["AccessCode"] = StoreFactory.OwnerPassword, });
        rejected.StatusCode.Should().Be(HttpStatusCode.OK);
        (await rejected.Content.ReadAsStringAsync()).Should().Contain("That code didn&rsquo;t work.");
        (await browser.GetAsync("/Catalog")).Location().Should().Be("/Maintenance");

        using HttpResponseMessage accepted = await browser.PostFormAsync(
            "/Maintenance",
            new Dictionary<string, string> { ["AccessCode"] = "test-maintenance-code", });
        accepted.Location().Should().Be("/");
        (await browser.GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await browser.GetAsync("/Owner")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.CreateBrowser().GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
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