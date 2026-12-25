using System.Net;
using System.Security.Cryptography;
using System.Text;
using AirbaseBakery.Core.Options;
using Resend;

namespace AirbaseBakery.Core.Email;

/// <summary>
/// Sends through Resend. Mailings go out in batches, and short-lived failures (rate limit, outage, lost connection)
/// are retried with the same idempotency key, so a retry can never deliver an email twice.
/// </summary>
public sealed class ResendEmailDelivery(IResend resend, IOptions<EmailOptions> options, TimeProvider clock) : IEmailDelivery
{
    /// <summary>The most emails Resend accepts in one batch request.</summary>
    public const int MaxBatchSize = 100;

    private const int MaxAttempts = 5;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        Resend.EmailMessage resendMessage = ToResend(message);
        string? key = message.OnlyOnce is null
            ? null
            : $"{message.OnlyOnce}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(message.To + message.Subject + message.PlainText)))[..32]}";
        await RetryAsync(k => resend.EmailSendAsync(k, resendMessage, cancellationToken), cancellationToken, key);
    }

    public async Task<IReadOnlyList<EmailDeliveryException?>> SendAllAsync(
        IReadOnlyList<EmailMessage> messages,
        CancellationToken cancellationToken = default)
    {
        var failures = new EmailDeliveryException?[messages.Count];
        for (int start = 0; start < messages.Count; start += MaxBatchSize)
        {
            try
            {
                List<Resend.EmailMessage> batch = messages.Skip(start).Take(MaxBatchSize).Select(ToResend).ToList();
                ResendResponse<EmailBatchResponse> response = await RetryAsync(
                    key => resend.EmailBatchAsync(key, batch, EmailBatchValidationMode.Permissive, cancellationToken),
                    cancellationToken);
                foreach (EmailBatchError error in response.Content?.Errors ?? [])
                {
                    failures[start + error.Index] = new EmailDeliveryException(
                        "Resend refused one or more addresses. Check them for typos.",
                        new InvalidOperationException(error.Message));
                }
            }
            catch (EmailDeliveryException ex) when (ex.InnerException is ResendException { ErrorType: ErrorType.DailyQuotaExceeded or ErrorType.MonthlyQuotaExceeded })
            {
                // The whole batch didn't fit in what is left of the limit, but some of it may.
                for (int i = start; i < messages.Count; i++)
                {
                    try
                    {
                        await SendAsync(messages[i], cancellationToken);
                    }
                    catch (EmailDeliveryException refused) when (refused.InnerException is ResendException { StatusCode: HttpStatusCode.UnprocessableEntity })
                    {
                        failures[i] = refused; // only this address
                    }
                    catch (EmailDeliveryException failure)
                    {
                        Array.Fill(failures, failure, i, messages.Count - i);
                        break;
                    }
                }

                break;
            }
            catch (EmailDeliveryException ex)
            {
                // A bad key, unverified domain, used-up quota or lasting outage would stop every later batch too.
                Array.Fill(failures, ex, start, messages.Count - start);
                break;
            }
        }

        return failures;
    }

    private Resend.EmailMessage ToResend(EmailMessage message)
    {
        var resendMessage = new Resend.EmailMessage
        {
            From = options.Value.From ?? throw new EmailDeliveryException("Email:From is not set."),
            Subject = message.Subject,
            TextBody = message.PlainText,
            HtmlBody = message.Html
        };
        resendMessage.To.Add(message.To);
        return resendMessage;
    }

    private async Task<T> RetryAsync<T>(Func<string, Task<T>> send, CancellationToken cancellationToken, string? key = null)
    {
        string idempotencyKey = key ?? Guid.NewGuid().ToString("N");
        for (int attempt = 1;; attempt++)
        {
            try
            {
                return await send(idempotencyKey);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt == MaxAttempts || !IsWorthRetrying(ex))
                {
                    throw new EmailDeliveryException(Explain(ex as ResendException), ex);
                }

                TimeSpan delay = (ex as ResendException)?.Limits?.RetryAfter is int seconds
                    ? TimeSpan.FromSeconds(seconds)
                    : TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
                await Task.Delay(delay < MaxRetryDelay ? delay : MaxRetryDelay, clock, cancellationToken);
            }
        }
    }

    private static bool IsWorthRetrying(Exception exception) => exception switch
    {
        ResendException { ErrorType: ErrorType.DailyQuotaExceeded or ErrorType.MonthlyQuotaExceeded } => false,
        ResendException
        {
            ErrorType: ErrorType.RateLimitExceeded or ErrorType.ConcurrentIdempotentRequests or ErrorType.HttpSendFailed
        } => true,
        ResendException resendException => resendException.StatusCode >= HttpStatusCode.InternalServerError,
        HttpRequestException or TaskCanceledException => true,
        _ => false
    };

    private string Explain(ResendException? exception) => exception switch
    {
        { ErrorType: ErrorType.DailyQuotaExceeded } =>
            "Today's Resend sending limit is used up. It resets at midnight UTC.",
        { ErrorType: ErrorType.MonthlyQuotaExceeded } =>
            "This month's Resend sending limit is used up.",
        { StatusCode: HttpStatusCode.TooManyRequests } =>
            "Resend is limiting how fast emails go out. Wait a few minutes and try again.",
        { StatusCode: HttpStatusCode.Forbidden, ErrorType: ErrorType.ValidationError } =>
            $"Resend won't send from {options.Value.From} yet. Verify that domain in Resend, then try again.",
        { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } or
            { ErrorType: ErrorType.MissingApiKey or ErrorType.InvalidApiKey or ErrorType.RestrictedApiKey } =>
            "Resend rejected the API key. Check Email:Resend:ApiKey.",
        { StatusCode: HttpStatusCode.BadRequest } when exception.Message.Contains("API key", StringComparison.OrdinalIgnoreCase) =>
            "Resend rejected the API key. Check Email:Resend:ApiKey.",
        { StatusCode: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError } =>
            "Resend refused the email. Check the address and Email:From; details are in the server logs.",
        _ => "Resend could not be reached. Try again in a few minutes."
    };
}
