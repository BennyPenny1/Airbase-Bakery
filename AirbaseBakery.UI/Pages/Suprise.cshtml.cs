using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages;

/// <summary>
/// Temporary: the Christmas surprise. To take it out, delete this page, Surprise.cshtml, Owner/SupriseEmail.cshtml,
/// js/suprise.js, SupriseTests.cs, the button in Owner/Emails.cshtml and the two paths in MaintenanceMiddleware.
/// </summary>
public class SupriseModel(StoreConfigReader storeConfig) : PageModel
{
    /// <summary>The link in the email carries the pass, so the site opens after the surprise while the closed sign is up.</summary>
    public async Task<IActionResult> OnGetAsync(string? pass)
    {
        if (pass is null)
        {
            // Someone signed in as the owner would otherwise end up on the dashboard instead of the site.
            if (User.IsInRole(Roles.Owner))
            {
                CustomerViewMiddleware.Start(HttpContext);
            }

            return Page();
        }

        if ((await storeConfig.GetAsync()).VisitorPassToken is { } current && VisitorPass.Matches(pass, current))
        {
            VisitorPass.Give(HttpContext, current);
        }

        return RedirectToPage(new { pass = (string?)null });
    }
}
