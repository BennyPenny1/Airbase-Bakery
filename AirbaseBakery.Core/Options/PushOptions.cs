namespace AirbaseBakery.Core.Options;

/// <summary>The key pair that lets the site send notifications to phones that added it. Bound from "Push".</summary>
public sealed class PushOptions
{
    public const string Section = "Push";

    /// <summary>Phones are signed up with this key. Changing it signs every phone out of notifications until it is next opened.</summary>
    public string? PublicKey { get; set; }

    /// <summary>Without both keys, notifications can't be turned on.</summary>
    public string? PrivateKey { get; set; }
}
