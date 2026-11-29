namespace AirbaseBakery.Core.Options;

/// <summary>Owner account created at startup when no owner exists. Bound from "OwnerSeed".</summary>
public sealed class OwnerSeedOptions
{
    public const string Section = "OwnerSeed";
    public string? Email { get; set; }
    public string? Password { get; set; }

    /// <summary>
    /// Development only: when an owner already exists, update its email and password to match
    /// <see cref="Email"/>/<see cref="Password"/> on every startup, so changing the config always works.
    /// Never set this in production.
    /// </summary>
    public bool SyncExistingOwner { get; set; }
}