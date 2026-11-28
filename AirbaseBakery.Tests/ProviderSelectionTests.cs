using AirbaseBakery.Core;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Images;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;

namespace AirbaseBakery.Tests;

/// <summary>Configuration chooses the integrations; constructing them makes no network calls.</summary>
public class ProviderSelectionTests
{
    private static ServiceProvider Build(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var environment = new HostingEnvironment { ContentRootPath = Path.GetTempPath() };
        return new ServiceCollection().AddLogging()
            .AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(environment)
            .AddAirbaseBakeryCore(configuration, environment)
            .BuildServiceProvider();
    }

    [Test]
    public void DefaultsAreLocalImagesAndNoEmail()
    {
        using var services = Build([]);
        services.GetRequiredService<IImageStore>().Should().BeOfType<LocalImageStore>();
        services.GetRequiredService<IEmailDelivery>().Should().BeOfType<UnconfiguredEmailDelivery>();
    }

    [Test]
    public void AzureProvidersAreSelectedByConfiguration()
    {
        using var services = Build(new()
        {
            ["Images:Provider"] = "AzureBlob",
            ["Images:BlobConnectionString"] = "UseDevelopmentStorage=true",
            ["Email:Provider"] = "AzureCommunicationServices",
            ["Email:From"] = "orders@example.com",
            ["Email:AcsConnectionString"] = "endpoint=https://example.communication.azure.com/;accesskey=" + Convert.ToBase64String(new byte[32])
        });
        services.GetRequiredService<IImageStore>().Should().BeOfType<AzureBlobImageStore>();
        services.GetRequiredService<IEmailDelivery>().Should().BeOfType<AcsEmailDelivery>();
    }

    [Test]
    public void SmtpCanStillBeUsed()
    {
        using var services = Build(new() { ["Email:Provider"] = "Smtp" });
        services.GetRequiredService<IEmailDelivery>().Should().BeOfType<SmtpEmailDelivery>();
    }
}
