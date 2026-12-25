using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Controllers;

/// <summary>Turns notifications on and off for the phone or computer someone is signed in on. Called by app.js.</summary>
[Authorize]
[AutoValidateAntiforgeryToken]
public sealed class PushController(PhoneNotices phones, IOptions<IdentityOptions> identity) : Controller
{
    /// <summary>Remembers which of the account's devices this browser is, so signing out can silence it.</summary>
    private const string DeviceCookie = "ab_push";

    public sealed record SignUp(string? Endpoint, string? PublicKey, string? Secret);

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    [HttpPost("/push/on")]
    public async Task<IActionResult> On([FromBody] SignUp? device, CancellationToken cancellationToken)
    {
        string? stamp = User.FindFirstValue(identity.Value.ClaimsIdentity.SecurityStampClaimType);
        if (stamp is null || device is null ||
            !await phones.AddAsync(UserId, stamp, device.Endpoint, device.PublicKey, device.Secret, NameOf(Request.Headers.UserAgent.ToString()), cancellationToken))
        {
            return BadRequest();
        }

        string hash = PhoneNotices.HashOf(device.Endpoint!);
        if (Request.Cookies[DeviceCookie] is { } earlier && earlier != hash)
        {
            await phones.RemoveAsync(UserId, earlier, cancellationToken); // The browser gave this device a new address.
        }

        Response.Cookies.Append(DeviceCookie, hash, new CookieOptions
        {
            Path = "/", HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, IsEssential = true, MaxAge = TimeSpan.FromDays(400)
        });
        return NoContent();
    }

    [HttpPost("/push/off")]
    public async Task<IActionResult> Off()
    {
        await ForgetThisDeviceAsync(HttpContext, User);
        return NoContent();
    }

    /// <summary>To all of the account's own devices.</summary>
    [HttpPost("/push/test")]
    public async Task<IActionResult> Test() =>
        await phones.ToCustomerAsync(UserId, new PhoneNotice(
            "It works!", "This is how Airbase Bakery will tell you things.", User.IsInRole(Core.Security.Roles.Owner) ? "/Owner" : "/", "test")) > 0
            ? NoContent()
            : StatusCode(StatusCodes.Status502BadGateway);

    /// <summary>Removes another of the account's devices, such as a lost phone.</summary>
    [HttpPost("/push/remove/{id:int}")]
    public async Task<IActionResult> Remove(int id, string? returnUrl)
    {
        await phones.RemoveAsync(UserId, id);
        TempData.Success("That device won't get notifications any more.");
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "~/");
    }

    public static bool IsThisDevice(HttpRequest request, PushDevice device) => request.Cookies[DeviceCookie] == device.EndpointHash;

    /// <summary>Whoever picks up the phone after someone signs out must not see their notifications.</summary>
    public static async Task ForgetThisDeviceAsync(HttpContext context, ClaimsPrincipal user)
    {
        if (context.Request.Cookies[DeviceCookie] is not { } hash)
        {
            return;
        }

        context.Response.Cookies.Delete(DeviceCookie, new CookieOptions { Path = "/", Secure = true });
        if (user.FindFirstValue(ClaimTypes.NameIdentifier) is { } userId)
        {
            await context.RequestServices.GetRequiredService<PhoneNotices>().RemoveAsync(userId, hash);
        }
    }

    /// <summary>What app.js needs to know about who is signed in, without giving away anything about the account.</summary>
    public static string Mark(params string?[] parts) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("push " + string.Join(' ', parts))))[..16];

    private static string NameOf(string agent) =>
        agent.Contains("iPhone") ? "iPhone"
        : agent.Contains("iPad") ? "iPad"
        : agent.Contains("Android") ? agent.Contains("Mobile") ? "Android phone" : "Android tablet"
        : agent.Contains("Windows") ? "Windows computer"
        : agent.Contains("Macintosh") ? "Mac"
        : "Computer";
}
