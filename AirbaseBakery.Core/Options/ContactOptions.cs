namespace AirbaseBakery.Core.Options;

/// <summary>Public contact details shown on the storefront. Bound from "Contact".</summary>
public sealed class ContactOptions
{
    public const string Section = "Contact";

    /// <summary>Ways customers can reach the owner, in display order. Configured under "Contact:Channels" in appsettings.json.</summary>
    public List<ContactChannel> Channels { get; set; } = [];

    /// <summary>Channels with a safe, usable link (https or mailto), in configured order.</summary>
    public IEnumerable<ContactChannel> Usable => Channels.Where(c => c.IsUsable);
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

    public bool IsUsable =>
        !string.IsNullOrWhiteSpace(Name) &&
        !string.IsNullOrWhiteSpace(Url) &&
        (IsEmail
            ? new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(Url.Trim()) &&
              Url.IndexOfAny(['?', '#', ' ']) < 0
            : Uri.TryCreate(Url.Trim(), UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps);
}