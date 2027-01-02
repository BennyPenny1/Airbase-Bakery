using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class MaintenanceModel(StoreConfigReader storeConfig) : PageModel
{
    public DateTime? BackDate { get; private set; }
    public string SignBadge { get; private set; } = "Oven warming up";
    public string SignHeading { get; private set; } = "We'll be back soon";
    public string SignMessage { get; private set; } = "We are undergoing a little maintenance. Thanks for your patience.";
    public string SignFooterNote { get; private set; } = "see you next pickup day!";

    /// <summary>A customer who just signed in would otherwise land back here with no reason.</summary>
    public bool IsSignedInCustomer => User.Identity?.IsAuthenticated == true && !User.IsInRole(Roles.Owner);

    public async Task<IActionResult> OnGetAsync()
    {
        ResolvedStoreConfig config = await storeConfig.GetAsync();
        if (!config.MaintenanceEnabled)
        {
            return RedirectToPage("/Index");
        }

        BackDate = config.MaintenanceBackDate;
        SignBadge = config.MaintenanceBadge;
        SignHeading = config.MaintenanceHeading;
        SignMessage = config.MaintenanceMessage;
        SignFooterNote = config.MaintenanceFooterNote;
        return Page();
    }
}
