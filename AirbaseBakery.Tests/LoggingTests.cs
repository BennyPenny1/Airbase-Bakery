using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AirbaseBakery.Tests;

public class LoggingTests
{
    [Test]
    public void ApplicationLogsThroughSerilog()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:Store", "Data Source=:memory:"));
        factory.Services.GetRequiredService<ILoggerFactory>().Should().BeOfType<Serilog.Extensions.Logging.SerilogLoggerFactory>();
    }
}
