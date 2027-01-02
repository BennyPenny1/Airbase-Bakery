using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Signs up an address typed on the site. It gets an email to confirm it first, so nobody can put someone else on the list.
/// The confirmed address of their own account goes straight on.
/// </summary>
public sealed class AlertSignups(PickupBroadcastService broadcast, IEmailSender email, IOptions<StripeOptions> site, ILogger<AlertSignups> logger)
{
    public const string CheckEmail = "Almost there. Open the email I just sent you to finish signing up.";

    /// <returns>Whether they are on the list now. Otherwise they have an email to open.</returns>
    public async Task<bool> AddAsync(string address, string? userId, IUrlHelper url)
    {
        PickupSubscriber subscriber = await broadcast.SubscribeAsync(address, userId, mustConfirm: true);
        if (subscriber.IsSubscribed)
        {
            return true;
        }

        string link = url.EmailedLink("/Unsubscribe", new { token = subscriber.UnsubscribeToken, again = true }, site.Value);
        try
        {
            await email.SendEmailAsync(subscriber.Email, CustomerEmails.BackOnListSubject, CustomerEmails.BackOnListBody(link));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not send the email that confirms a new sign up");
        }

        return false;
    }
}
