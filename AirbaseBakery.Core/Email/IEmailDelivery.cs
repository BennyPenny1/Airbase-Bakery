namespace AirbaseBakery.Core.Email;

public sealed record EmailMessage(string To, string Subject, string PlainText, string? Html = null);

/// <summary>
/// Sends email through Resend, SMTP, or <see cref="UnconfiguredEmailDelivery"/> when no provider is set.
/// (Named to avoid clashing with ASP.NET Identity's IEmailSender.)
/// </summary>
public interface IEmailDelivery
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a mailing, one private email per message, at whatever pace the provider allows.
    /// Returns one entry per message in the same order: null when it was accepted, otherwise why it failed.
    /// </summary>
    async Task<IReadOnlyList<EmailDeliveryException?>> SendAllAsync(
        IReadOnlyList<EmailMessage> messages,
        CancellationToken cancellationToken = default)
    {
        var failures = new EmailDeliveryException?[messages.Count];
        for (int i = 0; i < messages.Count; i++)
        {
            try
            {
                await SendAsync(messages[i], cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                failures[i] = EmailDeliveryException.From(ex);
            }
        }

        return failures;
    }
}

public sealed class UnconfiguredEmailDelivery : IEmailDelivery
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) =>
        throw new EmailDeliveryException("Email is not set up yet. Set Email:Provider.");
}
