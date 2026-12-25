using System.Security.Claims;
using AirbaseBakery.Core.Security;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Lets the owner use the site as a signed-in customer. While the cookie is set, the owner role is left out of each
/// request, so every shop page and permission check treats them as any other customer. It can only take the role away:
/// anyone else who sets the cookie gains nothing. Opening an admin address ends it, so there is always a way back.
/// </summary>
public sealed class CustomerViewMiddleware(RequestDelegate next)
{
    private const string Cookie = "ab_customer_view";
    private static readonly object ActiveKey = new();

    private static CookieOptions CookieOptions => new()
    {
        Path = "/",
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        IsEssential = true
    };

    public static bool IsActive(HttpContext context) => context.Items.ContainsKey(ActiveKey);

    /// <summary>Lasts until the owner switches back, signs out, or closes the browser.</summary>
    public static void Start(HttpContext context) => context.Response.Cookies.Append(Cookie, "1", CookieOptions);

    public static void Stop(HttpContext context) => context.Response.Cookies.Delete(Cookie, CookieOptions);

    public Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Cookies.ContainsKey(Cookie))
        {
            return next(context);
        }

        if (!context.User.IsInRole(Roles.Owner))
        {
            // Signed out, so the next sign-in starts as the owner again.
            Stop(context);
            return next(context);
        }

        if (AdminModeMiddleware.IsAdminAddress(context.Request.Path))
        {
            // Another tab saving or refreshing an admin tool works too, but doesn't end the visit to the shop.
            if (HttpMethods.IsGet(context.Request.Method) && AdminModeMiddleware.IsNavigation(context.Request))
            {
                Stop(context);
            }

            return next(context);
        }

        context.User = new ClaimsPrincipal(context.User.Identities.Select(identity => new ClaimsIdentity(
            identity.Claims.Where(claim => claim.Type != identity.RoleClaimType || claim.Value != Roles.Owner),
            identity.AuthenticationType,
            identity.NameClaimType,
            identity.RoleClaimType)));
        context.Items[ActiveKey] = true;
        return next(context);
    }
}
