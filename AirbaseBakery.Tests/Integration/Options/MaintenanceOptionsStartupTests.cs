using AirbaseBakery.Tests.TestSupport;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.Tests;

[TestFixture]
[Category("Integration")]
[Category("Maintenance")]
public class MaintenanceOptionsStartupTests
{
    [Test]
    public void EnabledMaintenanceWithoutBackDateFailsStartup()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?>
            {
                ["Maintenance:Enabled"] = "true",
                ["Maintenance:BackDate"] = null
            });

        Action start = () => factory.CreateBrowser();

        start.Should().Throw<OptionsValidationException>()
            .WithMessage("*Maintenance:BackDate*");
    }
}