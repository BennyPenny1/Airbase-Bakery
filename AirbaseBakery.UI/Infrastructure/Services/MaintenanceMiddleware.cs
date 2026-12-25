using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Infrastructure;

public sealed class MaintenanceMiddleware(
    RequestDelegate next,
    IDataProtectionProvider dataProtection)
{
    private const string BypassCookie = "ab_maint_bypass";
    private const string BypassPurpose = "AirbaseBakery.MaintenanceBypass";
    private const string BypassPayload = "owner";

    public async Task InvokeAsync(HttpContext context, StoreConfigReader storeConfig)
    {
        if (IsAllowedPath(context.Request.Path) || HasBypass(context))
        {
            await next(context);
            return;
        }

        ResolvedStoreConfig config = await storeConfig.GetAsync(context.RequestAborted);
        if (!config.MaintenanceEnabled || VisitorPass.IsHeld(context.Request, config.VisitorPassToken))
        {
            await next(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        context.Response.Redirect(context.Request.PathBase.Add("/Maintenance"));
    }

    public static void IssueBypassCookie(HttpContext context, IDataProtectionProvider dataProtection)
    {
        ITimeLimitedDataProtector
            protector = dataProtection.CreateProtector(BypassPurpose).ToTimeLimitedDataProtector();
        string value = protector.Protect(BypassPayload, TimeSpan.FromDays(7));
        context.Response.Cookies.Append(
            BypassCookie,
            value,
            new CookieOptions
            {
                Path = context.Request.PathBase.HasValue ? context.Request.PathBase.Value : "/",
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                MaxAge = TimeSpan.FromDays(7)
            });
    }

    private static bool IsAllowedPath(PathString path) =>
        path.StartsWithSegments("/Maintenance") ||
        path.Equals("/Error", StringComparison.OrdinalIgnoreCase) || // or a sign-in that fails would show the closed sign with no reason
        path.StartsWithSegments("/suprise", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/surprise", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/healthz") ||
        path.StartsWithSegments(VisitorPass.PathPrefix) || // checks its own secret
        path.Equals("/Identity/Account/Login", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/Identity/Account/LoginWith2fa", StringComparison.OrdinalIgnoreCase) ||
        // Whoever forgot the password, or was locked out by someone guessing it, must be able to get back in.
        path.StartsWithSegments("/Identity/Account/ForgotPassword", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Identity/Account/ForgotPasswordConfirmation", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Identity/Account/ResetPassword", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Identity/Account/ResetPasswordConfirmation", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Identity/Account/Lockout", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/Unsubscribe", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/fonts") ||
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

    private bool HasBypass(HttpContext context)
    {
        // Signed-in owners see the real site.
        if (context.User.Identity?.IsAuthenticated == true && context.User.IsInRole(Roles.Owner))
        {
            return true;
        }

        if (!context.Request.Cookies.TryGetValue(BypassCookie, out string? value) || string.IsNullOrEmpty(value))
        {
            return false;
        }

        try
        {
            ITimeLimitedDataProtector protector =
                dataProtection.CreateProtector(BypassPurpose).ToTimeLimitedDataProtector();
            return protector.Unprotect(value) == BypassPayload;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return false;
        }
    }
}