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
    [Test]
    public void DevelopmentRequiresOwnerSeedCredentials()
    {
        using ServiceProvider services = BuildServices(Environments.Development);

        Action readOptions = () => _ = services.GetRequiredService<IOptions<OwnerSeedOptions>>().Value;

        OptionsValidationException exception = readOptions.Should().Throw<OptionsValidationException>().Which;
        exception.Message.Should().Contain("OwnerSeed:Email").And.Contain("OwnerSeed:Password");
    }

    [Test]
    public void ProductionDoesNotRequireOwnerSeedCredentials()
    {
        using ServiceProvider services = BuildServices(Environments.Production);

        services.GetRequiredService<IOptions<OwnerSeedOptions>>().Value.Email.Should().BeNull();
    }

    private static ServiceProvider BuildServices(string environmentName)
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
            EnvironmentName = environmentName,
            ContentRootPath = Path.GetTempPath()
        };

        return new ServiceCollection().AddLogging()
            .AddAirbaseBakeryCore(configuration, environment)
            .BuildServiceProvider();
    }
}