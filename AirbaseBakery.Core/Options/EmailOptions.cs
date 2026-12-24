namespace AirbaseBakery.Core.Options;

/// <summary>Outgoing email (order notifications). Bound from "Email".</summary>
public sealed class EmailOptions
{
    public const string Section = "Email";
    public const string Resend = "Resend";
    public const string Smtp = "Smtp";

    /// <summary>"Resend" or "Smtp". Empty disables sending; notifications are recorded as failed and can be retried.</summary>
    public string? Provider { get; set; }

    public string? From { get; set; }

    /// <summary>Address that receives paid-order notifications.</summary>
    public string? Owner { get; set; }

    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    public string? Password { get; set; }
}