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

public sealed class OwnerSeedOptionsValidator : IValidateOptions<OwnerSeedOptions>
{
    public ValidateOptionsResult Validate(string? name, OwnerSeedOptions options)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Email))
        {
            errors.Add("OwnerSeed:Email is required in Development.");
        }

        if (string.IsNullOrWhiteSpace(options.Password))
        {
            errors.Add("OwnerSeed:Password is required in Development.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}