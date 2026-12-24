namespace AirbaseBakery.Core.Email;

/// <summary>An email that could not be sent. <see cref="Exception.Message"/> is plain text that is safe to show the owner.</summary>
public sealed class EmailDeliveryException(string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>Hides provider details, which stay on the inner exception for the logs.</summary>
    public static EmailDeliveryException From(Exception exception) =>
        exception as EmailDeliveryException ??
        new EmailDeliveryException("Email delivery failed. Check the email settings and server logs.", exception);
}
