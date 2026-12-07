using AirbaseBakery.Core.Options;
using Microsoft.Extensions.Options;

[TestFixture]
[Category("Unit")]
public class MaintenanceOptionsTests
{
    private static ValidateOptionsResult Run(MaintenanceOptions options) =>
        new MaintenanceOptionsValidator().Validate(null, options);

    [Test]
    public void EnabledWithBackDatePasses() =>
        Run(new MaintenanceOptions { Enabled = true, BackDate = new DateTime(2026, 12, 25), })
            .Succeeded.Should()
            .BeTrue();

    [Test]
    public void DisabledWithoutBackDatePasses() =>
        Run(new MaintenanceOptions { Enabled = false, }).Succeeded.Should().BeTrue();

    [Test]
    public void EnabledWithoutBackDateFails()
    {
        ValidateOptionsResult result = Run(new MaintenanceOptions { Enabled = true, });

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Maintenance:BackDate");
    }
}