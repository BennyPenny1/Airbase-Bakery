using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages;

/// <summary>Privacy notice. Business details come from Admin Store Settings / Site Content with safe defaults.</summary>
public class PrivacyModel(IOptions<PrivacyOptions> privacy, StoreConfigReader storeConfig) : PageModel
{
    public string? Location { get; private set; }
    public string Email { get; private set; } = string.Empty;
    public DateTime LastUpdated { get; private set; }

    public async Task OnGetAsync()
    {
        ResolvedStoreConfig config = await storeConfig.GetAsync();
        Location = config.BasedLocation;
        Email = config.PrimaryEmail;
        LastUpdated = config.PrivacyLastUpdated is { } d
            ? d.ToDateTime(TimeOnly.MinValue)
            : privacy.Value.LastUpdated;
    }
}
