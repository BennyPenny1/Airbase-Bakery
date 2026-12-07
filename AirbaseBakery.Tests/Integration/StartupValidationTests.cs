using AirbaseBakery.Tests.TestSupport;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.Tests;

/// <summary>
/// Bad configuration must stop the app from starting rather than surface later as a broken page. The individual
/// validation rules are covered by the option validator unit tests; these prove they are wired into startup.
/// </summary>
[Category("Integration")]
[Category("Configuration")]
public class StartupValidationTests
{
    private static void AssertStartupFails(Dictionary<string, string?> settings, params string[] expectedInMessage)
    {
        using var factory = new StoreFactory(settings);

        Action start = () => factory.CreateBrowser();

        string message = start.Should().Throw<OptionsValidationException>().Which.Message;
        foreach (string part in expectedInMessage)
        {
            message.Should().Contain(part);
        }
    }

    [Test]
    public void EnabledMaintenanceWithoutAReturnDate() =>
        AssertStartupFails(
            new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", ["Maintenance:BackDate"] = null, },
            "Maintenance:BackDate");

    [Test]
    public void MissingOwnerSeedCredentialsInDevelopment() =>
        AssertStartupFails(
            new Dictionary<string, string?> { ["OwnerSeed:Email"] = null, ["OwnerSeed:Password"] = null, },
            "OwnerSeed:Email",
            "OwnerSeed:Password");

    [Test]
    public void UnknownStoreTimeZone() =>
        AssertStartupFails(
            new Dictionary<string, string?> { ["Store:TimeZoneId"] = "Invalid/TimeZone", },
            "Store:TimeZoneId");

    [Test]
    public void ContactLinkWithAnUnsafeScheme() =>
        AssertStartupFails(
            new Dictionary<string, string?>
            {
                ["Store:Channels:3:Name"] = "Sketchy", ["Store:Channels:3:Url"] = "javascript:alert(1)",
            },
            "Sketchy");

    // Theme colours are written into a style block, so anything that is not a hex colour is a CSS injection risk.
    [TestCase("")]
    [TestCase("red;}body{display:none")]
    [TestCase("#123456\n")]
    public void ThemeColorThatIsNotAHexColor(string color) =>
        AssertStartupFails(new Dictionary<string, string?> { ["Branding:Colors:Text"] = color, }, "Branding:Colors:Text");
}
