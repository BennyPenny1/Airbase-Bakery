using AirbaseBakery.Core.Options;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.Tests;

[TestFixture]
[Category("Integration")]
[Category("Storefront")]
public class StoreOptionsIntegrationTests
{
    [Test]
    public async Task ContactChannelsComeFromConfiguration()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Store:Channels:1:Url"] = "baker@example.com",
                ["Store:Channels:2:Name"] = "Instagram",
                ["Store:Channels:2:Url"] = "https://instagram.com/airbasebakery"
            });
        string catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");
        catalog.Should()
            .Contain("facebook.com/p/Airbase-Bakery")
            .And.Contain("mailto:baker@example.com")
            .And.Contain("Email me")
            .And.Contain("https://instagram.com/airbasebakery");
    }

    [Test]
    public void UnsafeContactChannelFailsStartup()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Store:Channels:3:Name"] = "Sketchy",
                ["Store:Channels:3:Url"] = "javascript:alert(1)"
            });

        Action start = () => factory.CreateBrowser();

        start.Should().Throw<OptionsValidationException>().WithMessage("*Sketchy*");
    }
}