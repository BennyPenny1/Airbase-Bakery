using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests;

/// <summary>Temporary, like the page it tests.</summary>
[Category("Integration")]
public class SupriseTests
{
    [Test]
    public async Task TheSurpriseEmailOpensTheSurpriseAndThenTheClosedSite()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", }, emailDelivery: email);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/Owner/Emails")).Should().Contain("/Owner/SupriseEmail");
        await owner.PostFormAsync("/Owner/SupriseEmail", new Dictionary<string, string>
        {
            ["To"] = "friend@example.com", ["Subject"] = "Hello <you>", ["Message"] = "First line\nSecond line"
        });

        var sent = email.Sent.Should().ContainSingle().Subject;
        sent.To.Should().Be("friend@example.com");
        sent.Html.Should().Contain("Hello &lt;you&gt;").And.Contain("First line<br/>Second line");
        string link = Regex.Match(sent.PlainText, @"https?://\S+").Value;
        sent.Html.Should().Contain(link);

        HttpClient friend = factory.CreateBrowser();
        (await friend.GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
        (await friend.GetAsync("/suprise?pass=wrong")).Location().Should().Be("/suprise");
        (await friend.GetAsync("/Catalog")).Location().Should().Be("/Maintenance");
        (await friend.GetAsync(new Uri(link).PathAndQuery)).Location().Should().Be("/suprise");
        (await friend.GetStringAsync("/suprise")).Should().Contain("Whatup nerd");
        (await friend.GetAsync("/Catalog")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task TheSurpriseEndsOnTheSiteAsACustomerSeesItEvenForTheOwner()
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetAsync("/")).Location().Should().Be("/Owner");

        (await owner.GetAsync("/suprise")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await owner.GetAsync("/")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.GetStringAsync("/Catalog")).Should().Contain("Back to admin").And.NotContain("Owner tools");
    }

    [Test]
    public async Task AWrongAddressSendsNothing()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        using HttpResponseMessage response = await owner.PostFormAsync(
            "/Owner/SupriseEmail", new Dictionary<string, string> { ["To"] = "nope", ["Subject"] = "Hi", ["Message"] = "Hi" });
        (await response.Content.ReadAsStringAsync()).Should().Contain("Enter a valid email address.");
        email.Sent.Should().BeEmpty();
    }
}
