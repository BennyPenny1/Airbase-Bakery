namespace AirbaseBakery.Core.Options;

public sealed class MaintenanceOptions
{
    public const string Section = "Maintenance";
    public bool Enabled { get; set; } = true;
    public DateTime BackDate { get; set; }
}

public sealed class MaintenanceOptionsValidator : IValidateOptions<MaintenanceOptions>
{
    public ValidateOptionsResult Validate(string? name, MaintenanceOptions options) =>
        !options.Enabled || options.BackDate != default
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("Maintenance:BackDate is required when Maintenance:Enabled is true.");
}