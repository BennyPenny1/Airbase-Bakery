using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Identity.UI.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// Sends ASP.NET Identity emails (password reset, email change) through the configured <see cref="IEmailDelivery"/>
/// Email failures are logged, never shown as errors on account pages.
/// </summary>
public sealed class IdentityEmailSender(IEmailDelivery delivery, EmailBrand brand, ILogger<IdentityEmailSender> logger)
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
            await delivery.SendAsync(CustomerEmails.Account(email, subject, htmlMessage, await brand.GetLogoUrlAsync()));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Identity email '{Subject}' could not be sent", subject);
        }
    }
}
