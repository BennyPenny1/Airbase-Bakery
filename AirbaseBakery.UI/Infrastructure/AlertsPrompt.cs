using System.Security.Claims;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Whether to ask someone to turn on notifications about new pickup dates and offers (_AlertsPrompt).</summary>
public sealed class AlertsPrompt(PhoneNotices phones, PickupBroadcastService broadcast)
{
    /// <summary>
    /// Visitors are asked to make an account, and customers until one of their devices gets notifications. Where phones
    /// can't get any, being on the email list counts instead.
    /// </summary>
    public async Task<bool> IsNeededAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        if (user.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId)
        {
            return true;
        }

        return phones.IsConfigured
            ? (await phones.DevicesAsync(userId, cancellationToken)).Count == 0
            : !await broadcast.IsSubscribedAsync(user.FindFirstValue(ClaimTypes.Email) ?? user.Identity?.Name, cancellationToken);
    }
}
