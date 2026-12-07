using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Maintenance")]
public class MaintenanceTests
{
    [Test]
    public async Task MaintenancePageLoadsScopedStylesThatMatchItsMarkup()
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", });
        HttpClient visitor = factory.CreateBrowser();
        string html = await visitor.GetStringAsync("/Maintenance");
        Match stylesheetLink = Regex.Match(
            html,
            "<link rel=\"stylesheet\" href=\"(?<href>[^\"]*AirbaseBakery\\.UI[^\"]*\\.styles\\.css[^\"]*)\"");
        stylesheetLink.Success.Should().BeTrue();

        using HttpResponseMessage response =
            await visitor.GetAsync(WebUtility.HtmlDecode(stylesheetLink.Groups["href"].Value));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string css = await response.Content.ReadAsStringAsync();
        Match scopedRule = Regex.Match(css, @"\.maintenance-page(?<scope>\[b-[a-z0-9]+\])");
        scopedRule.Success.Should().BeTrue();
        string scopeAttribute = Regex.Escape(scopedRule.Groups["scope"].Value.Trim('[', ']'));
        Regex.IsMatch(
                html,
                "<div\\b(?=[^>]*class=\\\"[^\\\"]*\\bmaintenance-page\\b)(?=[^>]*" +
                scopeAttribute +
                "(?:=\\\"[^\\\"]*\\\")?)[^>]*>")
            .Should()
            .BeTrue();
    }

    [TestCase("2026-12-25")]
    [TestCase("2026-12-25T00:00:00Z")]
    [TestCase("2026-12-25T23:30:00-08:00")]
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
            ? new DateTime(2026, 12, 25)
            : DateTimeOffset.Parse(backDate, CultureInfo.InvariantCulture).LocalDateTime;
        string expectedDate = localDate.ToString("MMM d, yyyy").ToUpperInvariant();
        (await visitor.GetStringAsync("/Maintenance")).Should().Contain(expectedDate);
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
}