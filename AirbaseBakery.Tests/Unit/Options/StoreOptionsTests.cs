using AirbaseBakery.Core.Options;
using Microsoft.Extensions.Options;

public class StoreOptionsTests
{
    private static StoreOptions Valid() =>
        new()
        {
            Location = new ContactLocation { ShortName = "St. Edmund, UK", },
            Channels = [new ContactChannel { Name = "Email", Url = "baker@example.com", },]
        };

    private static ValidateOptionsResult Run(StoreOptions options) =>
        new StoreOptionsValidator().Validate(null, options);

    [Category("Unit")]
    [Test]
    public void ValidOptionsPass() => Run(Valid()).Succeeded.Should().BeTrue();

    [Category("Unit")]
    [Test]
    public void MissingLocationFails()
    {
        StoreOptions options = Valid();
        options.Location = null;

        ValidateOptionsResult result = Run(options);

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Store:Location");
    }

    [Category("Unit")]
    [Test]
    public void BlankLocationShortNameFails()
    {
        StoreOptions options = Valid();
        options.Location = new ContactLocation { ShortName = "  ", };

        Run(options).FailureMessage.Should().Contain("Store:Location:ShortName");
    }

    [Category("Unit")]
    [Test]
    public void NonHttpsMapUrlFails()
    {
        StoreOptions options = Valid();
        options.Location!.MapUrl = "javascript:alert(1)";

        Run(options).FailureMessage.Should().Contain("MapUrl");
    }

    [Category("Unit")]
    [Test]
    public void MissingEmailChannelFails()
    {
        StoreOptions options = Valid();
        options.Channels = [new ContactChannel { Name = "Instagram", Url = "https://instagram.com/x", },];

        Run(options).FailureMessage.Should().Contain("email");
    }
}