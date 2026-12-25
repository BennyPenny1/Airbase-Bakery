using Serilog.Events;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Keeps the secret part of emailed links out of the server log. Anyone holding the code can open the page.</summary>
public static class PrivateLinks
{
    private static readonly string[] Prefixes = ["/Messages/", "/CustomOrder/", "/calendar-feed/"];

    public static string Hide(string path) =>
        Prefixes.FirstOrDefault(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)) is { } prefix && path.Length > prefix.Length
            ? prefix + "***"
            : path;

    public static IEnumerable<LogEventProperty> LogProperties(HttpContext context, string path, double elapsed, int status) =>
    [
        new("RequestMethod", new ScalarValue(context.Request.Method)),
        new("RequestPath", new ScalarValue(Hide(path))),
        new("StatusCode", new ScalarValue(status)),
        new("Elapsed", new ScalarValue(elapsed))
    ];
}
