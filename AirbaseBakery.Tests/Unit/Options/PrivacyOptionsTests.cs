using AirbaseBakery.UI.Infrastructure;
using Microsoft.Extensions.Options;

[TestFixture]
[Category("Unit")]
public class PrivacyOptionsTests
{
    private static ValidateOptionsResult Run(PrivacyOptions options) =>
        new PrivacyOptionsValidator().Validate(null, options);

    [Test]
    public void ValidLastUpdatedPasses() =>
        Run(new PrivacyOptions { LastUpdated = new DateTime(2026, 1, 1), }).Succeeded.Should().BeTrue();

    [Test]
    public void MissingLastUpdatedFails()
    {
        ValidateOptionsResult result = Run(new PrivacyOptions());

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Privacy:LastUpdated is required.");
    }
}