using Serilog.Core;
using Serilog.Events;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Keeps the secret part of emailed links out of the server log. Anyone holding the code can open the page.</summary>
public static class PrivateLinks
{
    private static readonly string[] Prefixes = ["/Messages/", "/CustomOrder/", "/calendar-feed/", VisitorPass.PathPrefix + "/"];

    public static string Hide(string path) =>
        Prefixes.FirstOrDefault(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)) is { } prefix && path.Length > prefix.Length
            ? prefix + "***"
            : path;

    /// <summary>ASP.NET adds the address of the page to every line logged while it is made, so it is cleaned there too.</summary>
    public sealed class HideInLogs : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            foreach (string name in new[] { "RequestPath", "Path" })
            {
                if (logEvent.Properties.GetValueOrDefault(name) is ScalarValue { Value: { } path } && Hide(path.ToString()!) is var hidden && hidden != path.ToString())
                {
                    logEvent.AddOrUpdateProperty(new LogEventProperty(name, new ScalarValue(hidden)));
                }
            }
        }
    }

    public static IEnumerable<LogEventProperty> LogProperties(HttpContext context, string path, double elapsed, int status) =>
    [
        new("RequestMethod", new ScalarValue(context.Request.Method)),
        new("RequestPath", new ScalarValue(Hide(path))),
        new("StatusCode", new ScalarValue(status)),
        new("Elapsed", new ScalarValue(elapsed))
    ];
}
