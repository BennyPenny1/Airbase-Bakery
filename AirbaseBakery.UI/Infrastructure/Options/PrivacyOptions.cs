using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Infrastructure;

public sealed class PrivacyOptions
{
    public const string Section = "Privacy";

    /// <summary>
    /// The last date the privacy notice was updated.
    /// </summary>
    public DateTime LastUpdated { get; set; }
}

public sealed class PrivacyOptionsValidator : IValidateOptions<PrivacyOptions>
{
    public ValidateOptionsResult Validate(string? name, PrivacyOptions options) =>
        options.LastUpdated != default
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Privacy:LastUpdated is required.");
}