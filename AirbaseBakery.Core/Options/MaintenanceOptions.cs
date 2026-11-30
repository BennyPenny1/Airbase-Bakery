namespace AirbaseBakery.Core.Options;

public sealed class MaintenanceOptions
{
    public const string Section = "Maintenance";
    public bool Enabled { get; set; } = true;
    public DateTime BackDate { get; set; }

    // Code the owner enters on the maintenance page to get past it. Keep it in user secrets / app settings, not appsettings.json.
    public string? OwnerAccessCode { get; set; }
}

public sealed class MaintenanceOptionsValidator : IValidateOptions<MaintenanceOptions>
{
    public ValidateOptionsResult Validate(string? name, MaintenanceOptions options) =>
        !options.Enabled || options.BackDate != default
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Maintenance:BackDate is required when Maintenance:Enabled is true.");
}