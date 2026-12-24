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
            string text = Tags().Replace(System.Net.WebUtility.HtmlDecode(htmlMessage), string.Empty).Trim();
            string wrappedHtml = $"""
                <div style="font-family:'Radio Canada Big',Arial,sans-serif;background:#F5F3EE;color:#1E324A;padding:28px;max-width:560px;margin:0 auto;border:1.5px solid #1E324A;">
                  <p style="margin:0 0 8px;font-size:12px;letter-spacing:0.12em;text-transform:uppercase;color:#B87D3B;font-weight:700;">Airbase Bakery · Account</p>
                  <h1 style="margin:0 0 14px;font-size:24px;font-family:'Brygada 1918',Georgia,serif;">{System.Net.WebUtility.HtmlEncode(subject)}</h1>
                  <div style="font-size:15px;line-height:1.55;">{htmlMessage}</div>
                  <p style="margin:22px 0 0;font-size:12px;color:#4B5D73;border-top:1px solid #d9d3c7;padding-top:12px;">If you didn't request this email, you can safely ignore it.</p>
                </div>
                """;
            await delivery.SendAsync(new EmailMessage(email, "Airbase Bakery: " + subject, text, wrappedHtml));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Identity email '{Subject}' could not be sent", subject);
        }
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();
}