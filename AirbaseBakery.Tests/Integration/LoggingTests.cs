using AirbaseBakery.Tests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Configuration")]
public class LoggingTests
{
    [Test]
    public void ApplicationLogsThroughSerilog()
    {
        using var factory = new StoreFactory();
        factory.Services.GetRequiredService<ILoggerFactory>()
            .Should()
            .BeOfType<Serilog.Extensions.Logging.SerilogLoggerFactory>();
    }
}