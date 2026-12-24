using System.Security.Cryptography;
using System.Text;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class MaintenanceModel(
    StoreConfigReader storeConfig,
    IOptionsMonitor<MaintenanceOptions> maintenanceOptions,
    IDataProtectionProvider dataProtection,
    ILogger<MaintenanceModel> logger) : PageModel
{
    public DateTime BackDate { get; private set; }

    [BindProperty]
    public string? AccessCode { get; set; }

    public bool CodeRejected { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        ResolvedStoreConfig config = await storeConfig.GetAsync();
        if (!config.MaintenanceEnabled)
        {
            return RedirectToPage("/Index");
        }

        BackDate = config.MaintenanceBackDate;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        ResolvedStoreConfig config = await storeConfig.GetAsync();
        if (!config.MaintenanceEnabled)
        {
            return RedirectToPage("/Index");
        }

        BackDate = config.MaintenanceBackDate;

        // Key Vault secrets uploaded from a file can include a UTF-8 BOM and trailing whitespace.
        string? expected = maintenanceOptions.CurrentValue.OwnerAccessCode?.Trim().TrimStart('\uFEFF').Trim();
        string? entered = AccessCode?.Trim();
        if (string.IsNullOrEmpty(expected) ||
            string.IsNullOrEmpty(entered) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(entered), Encoding.UTF8.GetBytes(expected)))
        {
            // Never log the codes themselves, only why the attempt failed.
            logger.LogWarning(
                "Maintenance owner code rejected: {Reason}",
                string.IsNullOrEmpty(expected)
                    ? "Maintenance:OwnerAccessCode is not configured"
                    : "code did not match");
            CodeRejected = true;
            return Page();
        }

        MaintenanceMiddleware.IssueBypassCookie(HttpContext, dataProtection);
        return RedirectToPage("/Index");
    }
}
