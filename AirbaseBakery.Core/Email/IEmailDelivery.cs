namespace AirbaseBakery.Core.Email;

public sealed record EmailMessage(string To, string Subject, string PlainText, string? Html = null)
{
    /// <summary>Always one line. A typed name can end up in it, and a line break there could add a header.</summary>
    public string Subject { get; init; } = Subject.ReplaceLineEndings(" ");

    /// <summary>
    /// A name for an email that must never arrive twice, even when two copies of the site send it at the same moment.
    /// Resend drops the second one if the name and the words are the same.
    /// </summary>
    public string? OnlyOnce { get; init; }
}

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
        throw new EmailDeliveryException("Email isn't set up yet. Ask whoever looks after the site to connect it.");
}
