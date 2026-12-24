using System.Net;
using System.Net.Mail;
using AirbaseBakery.Core.Options;

namespace AirbaseBakery.Core.Email;

/// <summary>Sends outgoing email via SMTP using Email:Host, Email:Port, Email:Username, and Email:Password.</summary>
public sealed class SmtpEmailDelivery(IOptions<EmailOptions> options) : IEmailDelivery
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        EmailOptions settings = options.Value;
        string from = !string.IsNullOrWhiteSpace(settings.From)
            ? settings.From
            : throw new InvalidOperationException("Email:From is not configured.");
        string host = !string.IsNullOrWhiteSpace(settings.Host)
            ? settings.Host
            : throw new InvalidOperationException("Email:Host is not configured.");

        using var mail = new MailMessage
        {
            From = new MailAddress(from),
            Subject = message.Subject,
            Body = message.Html ?? message.PlainText,
            IsBodyHtml = !string.IsNullOrWhiteSpace(message.Html)
        };
        mail.To.Add(message.To);

        if (!string.IsNullOrWhiteSpace(message.Html) && !string.IsNullOrWhiteSpace(message.PlainText))
        {
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.PlainText, null, "text/plain"));
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.Html, null, "text/html"));
        }

        using var client = new SmtpClient(host, settings.Port > 0 ? settings.Port : 587)
        {
            EnableSsl = true,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        if (!string.IsNullOrWhiteSpace(settings.Username))
        {
            client.Credentials = new NetworkCredential(settings.Username, settings.Password ?? string.Empty);
        }

        await client.SendMailAsync(mail, cancellationToken);
    }
}
