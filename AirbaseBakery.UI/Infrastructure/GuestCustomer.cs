using System.Security.Claims;
using System.Security.Cryptography;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Who is shopping: the account, or for someone without one a random number in a cookie. It lets a guest pay for and
/// see the order they just made in this browser. Later they use the private link in their email.
/// </summary>
public sealed class GuestCustomer(IHttpContextAccessor accessor)
{
    public const string CookieName = "abk_guest";
    private string? made;

    private HttpContext Http => accessor.HttpContext ?? throw new InvalidOperationException("No active HTTP request.");

    public string? AccountId => Http.User.FindFirstValue(ClaimTypes.NameIdentifier);

    /// <summary>The guest this browser belongs to, also after they sign in. Never a short or guessable id.</summary>
    public string? GuestId =>
        made ?? (Http.Request.Cookies[CookieName] is { Length: 32 } value && value.All(char.IsAsciiHexDigitLower) ? Order.GuestPrefix + value : null);

    public string? CustomerId => AccountId ?? GuestId;

    /// <summary>Everyone this browser may act for.</summary>
    public List<string> Ids => new[] { AccountId, GuestId }.OfType<string>().ToList();

    public string EnsureId()
    {
        if (CustomerId is { } known)
        {
            return known;
        }

        string value = RandomNumberGenerator.GetHexString(32, lowercase: true);
        Http.Response.Cookies.Append(CookieName, value, new CookieOptions
        {
            HttpOnly = true,
            Secure = Http.Request.IsHttps,
            SameSite = SameSiteMode.Lax, // banks send people back here from their own site
            IsEssential = true,
            MaxAge = TimeSpan.FromDays(1) // someone else may use this computer tomorrow
        });
        return made = Order.GuestPrefix + value;
    }
}
