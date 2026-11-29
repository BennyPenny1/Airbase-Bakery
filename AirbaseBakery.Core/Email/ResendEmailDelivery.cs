using AirbaseBakery.Core.Options;
using Resend;

namespace AirbaseBakery.Core.Email;

public sealed class ResendEmailDelivery(IResend resend, IOptions<EmailOptions> options) : IEmailDelivery
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        EmailOptions settings = options.Value;

        string from = settings.From ?? throw new InvalidOperationException("Email:From is not configured.");

        var resendMessage = new Resend.EmailMessage
        {
            From = from,
            Subject = message.Subject,
            TextBody = message.PlainText,
            HtmlBody = message.Html
        };

        resendMessage.To.Add(message.To);

        await resend.EmailSendAsync(resendMessage, cancellationToken);
    }
}