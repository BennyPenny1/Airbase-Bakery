using System.Text.RegularExpressions;
using AirbaseBakery.Core.Email;
using Microsoft.AspNetCore.Identity.UI.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Sends ASP.NET Identity emails (password reset, email change) through the configured <see cref="IEmailDelivery"/>
/// (Azure Communication Services or SMTP). Email failures are logged, never shown as errors on account pages.
/// </summary>
public sealed partial class IdentityEmailSender(IEmailDelivery delivery, ILogger<IdentityEmailSender> logger)
    : IEmailSender
{
    public async Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        // Accounts don't require email confirmation, so the stock "Confirm your email" message would only confuse customers.
        if (subject.Equals("Confirm your email", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (delivery is UnconfiguredEmailDelivery)
        {
            logger.LogWarning("Identity email '{Subject}' not sent: no email provider is configured", subject);
            return;
        }

        try
        {
            string text = Tags().Replace(System.Net.WebUtility.HtmlDecode(htmlMessage), string.Empty);
            await delivery.SendAsync(new EmailMessage(email, "Airbase Bakery: " + subject, text, htmlMessage));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Identity email '{Subject}' could not be sent", subject);
        }
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();
}