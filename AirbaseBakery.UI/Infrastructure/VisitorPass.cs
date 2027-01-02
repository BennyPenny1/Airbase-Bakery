using System.Security.Cryptography;
using System.Text;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// The owner's private link that shows the real site while everyone else sees the closed sign. It gives no owner
/// access. The browser keeps the link's secret, so a new link, or none, shuts out everyone who used the old one.
/// It is only good for one closing: putting the sign up again forgets it.
/// </summary>
public static class VisitorPass
{
    public const string PathPrefix = "/welcome";
    private const string Cookie = "ab_visitor_pass";

    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string Url(HttpRequest request, string token) =>
        $"{request.Scheme}://{request.Host}{request.PathBase}{PathPrefix}/{token}";

    public static bool IsHeld(HttpRequest request, string? token) => Matches(request.Cookies[Cookie], token);

    public static bool Matches(string? given, string? token) =>
        !string.IsNullOrEmpty(given) && !string.IsNullOrEmpty(token) &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(token));

    public static void Give(HttpContext context, string token) =>
        context.Response.Cookies.Append(Cookie, token, new CookieOptions
        {
            Path = context.Request.PathBase.HasValue ? context.Request.PathBase.Value : "/",
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            MaxAge = TimeSpan.FromDays(365)
        });
}
