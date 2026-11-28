using AirbaseBakery.Core.Options;
using Azure;
using Azure.Communication.Email;
using Azure.Identity;

namespace AirbaseBakery.Core.Email;

/// <summary>
/// Sends email through Azure Communication Services. Uses managed identity with <see cref="EmailOptions.AcsEndpoint"/>,
/// or <see cref="EmailOptions.AcsConnectionString"/>. The sender (<see cref="EmailOptions.From"/>) must be a verified
/// address on a domain connected to the ACS Email resource.
/// </summary>
public sealed class AcsEmailDelivery : IEmailDelivery
{
    private readonly EmailClient client;
    private readonly string from;

    public AcsEmailDelivery(IOptions<EmailOptions> options)
    {
        var settings = options.Value;
        from = settings.From ?? throw new InvalidOperationException("Email:From is required for Azure Communication Services.");
        client = !string.IsNullOrWhiteSpace(settings.AcsConnectionString)
            ? new EmailClient(settings.AcsConnectionString)
            : new EmailClient(new Uri(settings.AcsEndpoint ?? throw new InvalidOperationException("Email:AcsEndpoint or Email:AcsConnectionString is required.")), new DefaultAzureCredential());
    }

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        var operation = await client.SendAsync(WaitUntil.Completed, from, message.To, message.Subject, htmlContent: message.Html, plainTextContent: message.PlainText, cancellationToken: cancellationToken);
        if (operation.Value.Status != EmailSendStatus.Succeeded)
            throw new InvalidOperationException($"Azure Communication Services reported status {operation.Value.Status}.");
    }
}
