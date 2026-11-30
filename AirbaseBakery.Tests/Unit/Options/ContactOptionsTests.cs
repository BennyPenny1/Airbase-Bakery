using AirbaseBakery.Core.Options;
using Microsoft.Extensions.Options;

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

    [Category("Unit")]
    [Test]
    public void ValidOptionsPass() => Run(Valid()).Succeeded.Should().BeTrue();

    [Category("Unit")]
    [Test]
    public void MissingLocationFails()
    {
        ContactOptions options = Valid();
        options.Location = null;

        ValidateOptionsResult result = Run(options);

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Contact:Location");
    }

    [Category("Unit")]
    [Test]
    public void BlankLocationShortNameFails()
    {
        ContactOptions options = Valid();
        options.Location = new ContactLocation { ShortName = "  " };

        Run(options).FailureMessage.Should().Contain("Contact:Location:ShortName");
    }

    [Category("Unit")]
    [Test]
    public void NonHttpsMapUrlFails()
    {
        ContactOptions options = Valid();
        options.Location!.MapUrl = "javascript:alert(1)";

        Run(options).FailureMessage.Should().Contain("MapUrl");
    }

    [Category("Unit")]
    [Test]
    public void MissingEmailChannelFails()
    {
        ContactOptions options = Valid();
        options.Channels = [new ContactChannel { Name = "Instagram", Url = "https://instagram.com/x" }];

        Run(options).FailureMessage.Should().Contain("email");
    }

}