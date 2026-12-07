using AirbaseBakery.Core;
using AirbaseBakery.Core.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.Tests;

[TestFixture]
[Category("Integration")]
[Category("Configuration")]
public class OwnerSeedOptionsRegistrationTests
{
    // Development without credentials failing is covered by StartupValidationTests.
    [Test]
    public void ProductionDoesNotRequireOwnerSeedCredentials()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Database:Provider"] = "Sqlite",
                    ["ConnectionStrings:Store"] = "Data Source=:memory:"
                })
            .Build();
        var environment = new HostingEnvironment
        {
            EnvironmentName = Environments.Production,
            ContentRootPath = Path.GetTempPath()
        };
        using ServiceProvider services = new ServiceCollection().AddLogging()
            .AddAirbaseBakeryCore(configuration, environment)
            .BuildServiceProvider();

        services.GetRequiredService<IOptions<OwnerSeedOptions>>().Value.Email.Should().BeNull();
    }
}
