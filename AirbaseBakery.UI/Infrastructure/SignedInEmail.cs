using System.Security.Claims;

namespace AirbaseBakery.UI.Infrastructure;

public static class SignedInEmail
{
    /// <summary>The address they signed in with. Null for someone who isn't signed in.</summary>
    public static string? Email(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.Email) ?? user.Identity?.Name;
}
