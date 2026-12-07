using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Options;

/// <summary>Store configuration, including public contact details and the store time zone.</summary>
public sealed class StoreOptions
{
    public const string Section = "Store";

    public string TimeZoneId { get; set; } = "Europe/London";

    /// <summary>Where customers can collect orders or where the bakery serves. Optional.</summary>
    public ContactLocation? Location { get; set; }

    /// <summary>Ways customers can reach the owner, in display order. Configured under "Store:Channels" in appsettings.json.</summary>
    public List<ContactChannel> Channels { get; set; } = [];

    /// <summary>The first usable email channel's address</summary>
    public string Email => Channels.First(c => c.IsEmail).Url.Trim();
}

public sealed class StoreOptionsValidator : IValidateOptions<StoreOptions>
{
    private static readonly EmailAddressAttribute EmailCheck = new();

    public ValidateOptionsResult Validate(string? name, StoreOptions options)
    {
        var errors = new List<string>();

        if (!IsValidTimeZone(options.TimeZoneId))
        {
            errors.Add("Store:TimeZoneId must be a valid time zone ID.");
        }

        if (options.Channels.Count == 0)
        {
            errors.Add("Store:Channels needs at least one channel, including an email.");
        }

        if (options.Location is null || string.IsNullOrWhiteSpace(options.Location.ShortName))
        {
            errors.Add("Store:Location:ShortName is required.");
        }

        if (options.Location is { MapUrl: { } mapUrl, } &&
            !string.IsNullOrWhiteSpace(mapUrl) &&
            !(Uri.TryCreate(mapUrl.Trim(), UriKind.Absolute, out Uri? map) && map.Scheme == Uri.UriSchemeHttps))
        {
            errors.Add("Store:Location:MapUrl must be an https:// URL.");
        }

        for (int i = 0; i < options.Channels.Count; i++)
        {
            ContactChannel channel = options.Channels[i];
            string? problem = Check(channel);
            if (problem is not null)
            {
                errors.Add($"Store:Channels:{i} ('{channel.Name}') {problem}");
            }
        }

        if (options.Channels.Count > 0 && !options.Channels.Any(c => c.IsEmail))
        {
            errors.Add("Store:Channels needs an email channel (a Url that is an email address).");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static bool IsValidTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        try
        {
            TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }

    /// <summary>Returns what is wrong with a channel, or null if it is fine.</summary>
    private static string? Check(ContactChannel channel)
    {
        if (string.IsNullOrWhiteSpace(channel.Name))
        {
            return "needs a Name.";
        }

        string url = channel.Url.Trim();
        if (url.Length == 0)
        {
            return "needs a Url.";
        }

        if (channel.IsEmail)
        {
            bool valid = EmailCheck.IsValid(url) && url.IndexOfAny(['?', '#', ' ',]) < 0;
            return valid ? null : "has an invalid email address.";
        }

        bool isHttps = Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps;
        return isHttps ? null : "must be an https:// URL or an email address.";
    }
}

/// <summary>One contact method, e.g. Facebook, Instagram or email.</summary>
public sealed class ContactChannel
{
    /// <summary>Short name, e.g. "Facebook".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>https:// link, or a plain email address (turned into a mailto: link).</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Button text; defaults to the name.</summary>
    public string? Label { get; set; }

    public string Text => string.IsNullOrWhiteSpace(Label) ? Name : Label;
    public bool IsEmail => !Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Url.Contains('@');
    public string Href => IsEmail ? "mailto:" + Url.Trim() : Url.Trim();
}

public sealed class ContactLocation
{
    /// <summary>Public-facing summary, e.g. "Collection in Leeds" or "Delivering within 10 miles of LS6".</summary>
    public string ShortName { get; set; } = string.Empty;

    /// <summary>Optional full address, only if you want it shown publicly.</summary>
    public string? Address { get; set; }

    /// <summary>Optional https link to a map.</summary>
    public string? MapUrl { get; set; }
}