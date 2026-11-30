using AirbaseBakery.Core.Options;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Extensions.Options;

[TestFixture]
public class ContactOptionsTests
{
    private static ContactOptions Valid() =>
        new()
        {
            Location = new ContactLocation { ShortName = "St. Edmund, UK" },
            Channels = [new ContactChannel { Name = "Email", Url = "baker@example.com" }]
        };

    private static ValidateOptionsResult Run(ContactOptions options) =>
        new ContactOptionsValidator().Validate(null, options);

    [Test]
    public void ValidOptionsPass() => Run(Valid()).Succeeded.Should().BeTrue();

    [Test]
    public void MissingLocationFails()
    {
        ContactOptions options = Valid();
        options.Location = null;

        ValidateOptionsResult result = Run(options);

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Contact:Location");
    }

    [Test]
    public void BlankLocationShortNameFails()
    {
        ContactOptions options = Valid();
        options.Location = new ContactLocation { ShortName = "  " };

        Run(options).FailureMessage.Should().Contain("Contact:Location:ShortName");
    }

    [Test]
    public void NonHttpsMapUrlFails()
    {
        ContactOptions options = Valid();
        options.Location!.MapUrl = "javascript:alert(1)";

        Run(options).FailureMessage.Should().Contain("MapUrl");
    }

    [Test]
    public void MissingEmailChannelFails()
    {
        ContactOptions options = Valid();
        options.Channels = [new ContactChannel { Name = "Instagram", Url = "https://instagram.com/x" }];

        Run(options).FailureMessage.Should().Contain("email");
    }

    [Category("Storefront")]
    [Test]
    public async Task ContactChannelsComeFromConfiguration()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Contact:Channels:1:Url"] = "baker@example.com",
                ["Contact:Channels:2:Name"] = "Instagram",
                ["Contact:Channels:2:Url"] = "https://instagram.com/airbasebakery"
            });
        string catalog = await factory.CreateBrowser().GetStringAsync("/Catalog");
        catalog.Should()
            .Contain("facebook.com/p/Airbase-Bakery")
            .And.Contain("mailto:baker@example.com")
            .And.Contain("Email me")
            .And.Contain("https://instagram.com/airbasebakery");
    }

    [Category("Storefront")]
    [Test]
    public void UnsafeContactChannelFailsStartup()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Contact:Channels:3:Name"] = "Sketchy",
                ["Contact:Channels:3:Url"] = "javascript:alert(1)"
            });

        Action start = () => factory.CreateBrowser();

        start.Should().Throw<OptionsValidationException>().WithMessage("*Sketchy*");
    }
}