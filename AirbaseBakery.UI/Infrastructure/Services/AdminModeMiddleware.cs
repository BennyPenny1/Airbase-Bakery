using AirbaseBakery.Core.Security;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Keeps the owner in the admin tools: opening a shop page takes them to its admin version. They see the shop either as
/// a customer (<see cref="CustomerViewMiddleware"/>) or while editing the site, which means changing words on the page
/// or trying out a palette or season. Shop pages can therefore be written for customers only.
/// </summary>
public sealed class AdminModeMiddleware(RequestDelegate next)
{
    private const string EditCookie = "ab_site_edit";
    private const string Dashboard = "/Owner";
    private static readonly object EditingKey = new();

    /// <summary>Shop pages with something to edit or preview.</summary>
    private static readonly HashSet<string> EditablePages = new(StringComparer.OrdinalIgnoreCase)
    {
        "/Index", "/About", "/Catalog", "/Contact", "/CustomRequest"
    };

    /// <summary>Pages that only make sense for a customer, and what the owner gets instead.</summary>
    private static readonly Dictionary<string, string> CustomerPages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["/Cart"] = Dashboard,
        ["/Checkout"] = Dashboard,
        ["/CheckoutResult"] = "/Owner/Orders",
        ["/CustomRequestSent"] = "/Owner/CustomRequests",
        ["/Orders"] = "/Owner/Orders",
        ["/Orders/Confirmation"] = "/Owner/Orders",
        ["/Messages/Index"] = "/Owner/Messages"
    };

    private static CookieOptions CookieOptions => new()
    {
        Path = "/", HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, IsEssential = true
    };

    /// <summary>The shop page has words the owner can click to change.</summary>
    public static bool HasEditableWords(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<PageActionDescriptor>()?.ViewEnginePath is "/Index" or "/About" or "/Catalog";

    /// <summary>Addresses that are only ever used by the owner, as the owner.</summary>
    public static bool IsAdminAddress(PathString path) =>
        path.StartsWithSegments(Dashboard, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/edit-site") ||
        path.StartsWithSegments("/theme-preview") ||
        path.StartsWithSegments("/customer-view/start");

    /// <summary>The owner is on a shop page to change how it looks or reads.</summary>
    public static bool IsEditing(HttpContext context) => context.Items.ContainsKey(EditingKey);

    /// <summary>The page is shown with the admin menu: every admin tool, and anything else the owner opens.</summary>
    public static bool IsAdminScreen(HttpContext context) =>
        context.Request.Path.StartsWithSegments(Dashboard, StringComparison.OrdinalIgnoreCase) ||
        context.User.IsInRole(Roles.Owner) && !IsEditing(context);

    /// <summary>Lasts until the owner opens an admin tool again or closes the browser.</summary>
    public static void StartEditing(HttpContext context) => context.Response.Cookies.Append(EditCookie, "1", CookieOptions);

    public Task InvokeAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) ||
            !context.User.IsInRole(Roles.Owner) ||
            context.GetEndpoint()?.Metadata.GetMetadata<PageActionDescriptor>() is not { AreaName: null } descriptor)
        {
            return next(context);
        }

        string page = descriptor.ViewEnginePath;
        bool hasCookie = context.Request.Cookies.ContainsKey(EditCookie);
        if (CustomerPages.TryGetValue(page, out string? adminPage))
        {
            return GoTo(context, adminPage);
        }

        if (EditablePages.Contains(page))
        {
            if (!hasCookie && !context.Request.Query.ContainsKey("season"))
            {
                return GoTo(context, Dashboard);
            }

            if (!hasCookie)
            {
                StartEditing(context);
            }

            context.Items[EditingKey] = true;
        }
        else if (hasCookie && IsNavigation(context.Request) && page.StartsWith(Dashboard + "/", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.Cookies.Delete(EditCookie, CookieOptions);
        }

        return next(context);
    }

    /// <summary>False for a page refreshing part of itself in another tab.</summary>
    public static bool IsNavigation(HttpRequest request) =>
        !request.Headers.ContainsKey("HX-Request") || request.Headers.ContainsKey("HX-Boosted");

    private static Task GoTo(HttpContext context, string page)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Redirect(context.Request.PathBase.Add(page));
        return Task.CompletedTask;
    }
}
