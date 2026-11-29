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