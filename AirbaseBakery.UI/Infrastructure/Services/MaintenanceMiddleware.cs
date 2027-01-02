using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Shows the closed sign to everyone but the owner and whoever holds the owner's private link.</summary>
public sealed class MaintenanceMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, StoreConfigReader storeConfig)
    {
        if (IsAllowedPath(context.Request.Path) || !await IsShutOutAsync(context, storeConfig))
        {
            await next(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        if (context.Request.Headers.ContainsKey("HX-Request"))
        {
            // A page left open from before the closing: htmx ignores the sign's 503, so the whole page goes there instead.
            context.Response.Headers["HX-Redirect"] = context.Request.PathBase.Add("/Maintenance").Value;
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }

        context.Response.Redirect(context.Request.PathBase.Add("/Maintenance"));
    }

    /// <summary>Whether the closed sign is up for this person. The pages they can still open, such as sign-in, then stand alone, without the menus.</summary>
    public static async Task<bool> IsShutOutAsync(HttpContext context, StoreConfigReader storeConfig)
    {
        if (context.User.IsInRole(Roles.Owner))
        {
            return false;
        }

        ResolvedStoreConfig config = await storeConfig.GetAsync(context.RequestAborted);
        return config.MaintenanceEnabled && !VisitorPass.IsHeld(context.Request, config.VisitorPassToken);
    }

    private static bool IsAllowedPath(PathString path) =>
        path.StartsWithSegments("/Maintenance") ||
        path.Equals("/Error", StringComparison.OrdinalIgnoreCase) || // or a sign-in that fails would show the closed sign with no reason
        path.StartsWithSegments("/healthz") ||
        path.Equals("/robots.txt") || path.Equals("/sitemap.xml") || // search engines stop reading a site that hides these
        path.StartsWithSegments(VisitorPass.PathPrefix) || // checks its own secret
        path.Equals("/Identity/Account/Login", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/Identity/Account/LoginWith2fa", StringComparison.OrdinalIgnoreCase) ||
        // Whoever forgot the password, or was locked out by someone guessing it, must be able to get back in.
        path.StartsWithSegments("/Identity/Account/ForgotPassword", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Identity/Account/ForgotPasswordConfirmation", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Identity/Account/ResetPassword", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Identity/Account/ResetPasswordConfirmation", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/Identity/Account/ConfirmEmail", StringComparison.OrdinalIgnoreCase) || // the link only works for a day
        path.StartsWithSegments("/Identity/Account/Lockout", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Unsubscribe", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/fonts") ||
        path.Equals("/sw.js") || path.Equals("/site.webmanifest") || path.Equals("/Offline", StringComparison.OrdinalIgnoreCase) || // the phone app
        path.StartsWithSegments("/brand") ||
        path.StartsWithSegments("/media") || // photos in emails, and the logo on the closed sign
        path.Value?.EndsWith(".styles.css", StringComparison.OrdinalIgnoreCase) == true ||
        // Calendar apps (Google Calendar) fetch the owner feed without a session; the URL token protects it.
        path.StartsWithSegments(Controllers.CalendarFeedController.PathPrefix) ||
        // Stripe signs webhook deliveries with WebhookSecret; never redirect them to the maintenance page.
        path.StartsWithSegments("/api/stripe/webhook") ||
        path.StartsWithSegments("/css") ||
        path.StartsWithSegments("/js") ||
        path.StartsWithSegments("/lib") ||
        path.StartsWithSegments("/images") ||
        path.StartsWithSegments("/img");
}
