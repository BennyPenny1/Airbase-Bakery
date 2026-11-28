using System.Net;
using System.Net.Mail;
using AirbaseBakery.Core.Options;

namespace AirbaseBakery.Core.Email;

public sealed record EmailMessage(string To, string Subject, string PlainText, string? Html = null);

/// <summary>
/// Sends transactional email. Implementations: SMTP, Azure Communication Services, and
/// <see cref="UnconfiguredEmailDelivery"/> when no provider is set.
/// (Named to avoid clashing with ASP.NET Identity's IEmailSender.)
/// </summary>
public interface IEmailDelivery
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}

public sealed class UnconfiguredEmailDelivery : IEmailDelivery
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Email is not configured. Set Email:Provider.");
}

public sealed class SmtpEmailDelivery(IOptions<EmailOptions> options) : IEmailDelivery
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        var host = settings.Host ?? throw new InvalidOperationException("Email:Host is not configured.");
        var from = settings.From ?? throw new InvalidOperationException("Email:From is not configured.");
        using var client = new SmtpClient(host, settings.Port) { EnableSsl = true };
        if (!string.IsNullOrEmpty(settings.Username)) client.Credentials = new NetworkCredential(settings.Username, settings.Password);
        using var mail = new MailMessage(from, message.To) { Subject = message.Subject, Body = message.PlainText };
        if (message.Html is not null)
            mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(message.Html, null, "text/html"));
        await client.SendMailAsync(mail, cancellationToken);
    }
}
