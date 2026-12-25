namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Signing in brings people back to the page they were on.</summary>
public static class ComeBack
{
    public static string? Address(HttpContext context)
    {
        string path = context.Request.Path.Value ?? "/";
        if (path.StartsWith("/Identity", StringComparison.OrdinalIgnoreCase))
        {
            return context.Request.Query["returnUrl"];
        }

        return path is "/" or "/Error" || !HttpMethods.IsGet(context.Request.Method) ? null : path + context.Request.QueryString;
    }
}
