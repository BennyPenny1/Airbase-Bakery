using System.Security.Claims;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Asks a customer to prove that their account's address is theirs. They can sign in and order without it, but nothing
/// that belongs to the address itself is theirs until then: news emails and private pickups the owner makes for it.
/// </summary>
public sealed class EmailConfirmations(
    UserManager<IdentityUser> users, IEmailSender sender, IEmailDelivery delivery, IOptions<StripeOptions> site)
{
    /// <summary>The address they still have to confirm. Null when there is nothing to ask, or no way to send the link.</summary>
    public async Task<string?> WaitingForAsync(ClaimsPrincipal user) =>
        delivery is not UnconfiguredEmailDelivery && await users.GetUserAsync(user) is { EmailConfirmed: false } account ? account.Email : null;

    /// <returns>What to tell them, or null when nothing was sent.</returns>
    public async Task<string?> SendAsync(IdentityUser user, IUrlHelper url)
    {
        if (delivery is UnconfiguredEmailDelivery || user.EmailConfirmed || string.IsNullOrWhiteSpace(user.Email))
        {
            return null;
        }

        string code = await users.GenerateEmailConfirmationTokenAsync(user);
        string link = url.EmailedLink(
            "/Account/ConfirmEmail", new { area = "Identity", userId = user.Id, code = EmailedLinks.Encode(code) }, site.Value);
        await sender.SendEmailAsync(user.Email, CustomerEmails.ConfirmEmailSubject, CustomerEmails.ConfirmEmailBody(link));
        return $"Check {user.Email} and open the link to confirm your email.";
    }
}
