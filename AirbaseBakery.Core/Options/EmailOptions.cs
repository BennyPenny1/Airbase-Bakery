using System.Net.Mail;

namespace AirbaseBakery.Core.Options;

/// <summary>Outgoing email (order notifications). Bound from "Email".</summary>
public sealed class EmailOptions
{
    public const string Section = "Email";
    public const string Resend = "Resend";
    public const string Smtp = "Smtp";

    /// <summary>"Resend" or "Smtp". Empty disables sending; notifications are recorded as failed and can be retried.</summary>
    public string? Provider { get; set; }

    /// <summary>Sender, on a domain the provider has verified: "Airbase Bakery &lt;hq@example.com&gt;". Replies go here.</summary>
    public string? From { get; set; }

    /// <summary>Address that receives paid-order notifications.</summary>
    public string? Owner { get; set; }

    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
}

/// <summary>Stops a half-finished email setup at startup, before a customer's email is lost.</summary>
public sealed class EmailOptionsValidator : IValidateOptions<EmailOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Provider))
        {
            return ValidateOptionsResult.Success;
        }

        var errors = new List<string>();
        if (!options.Provider.Equals(EmailOptions.Resend, StringComparison.OrdinalIgnoreCase) &&
            !options.Provider.Equals(EmailOptions.Smtp, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("Email:Provider must be Resend or Smtp, or empty to turn email off.");
        }

        if (!MailAddress.TryCreate(options.From, out _))
        {
            errors.Add("Email:From must be an address such as Airbase Bakery <hq@example.com>.");
        }

        if (!MailAddress.TryCreate(options.Owner, out _))
        {
            errors.Add("Email:Owner must be the address that receives order notifications.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}