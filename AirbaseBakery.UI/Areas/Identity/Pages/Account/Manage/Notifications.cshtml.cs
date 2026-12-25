using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account.Manage;

[Authorize]
public class NotificationsModel(
    UserManager<IdentityUser> userManager,
    PickupBroadcastService broadcast,
    PhoneNotices phones) : PageModel
{
    [BindProperty]
    public bool NotifyNewPickupDates { get; set; }

    /// <summary>New pickup dates and offers on their phone too, not only their own orders.</summary>
    [BindProperty]
    public bool PhoneNews { get; set; }

    public bool PhonesConfigured => phones.IsConfigured;
    public IReadOnlyList<PushDevice> Devices { get; private set; } = [];

    public string UserEmail { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync()
    {
        IdentityUser? user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return NotFound();
        }

        UserEmail = user.Email ?? string.Empty;
        Devices = await phones.DevicesAsync(user.Id);
        PhoneNews = Devices.Any(d => d.WantsNews);
        NotifyNewPickupDates = await broadcast.IsSubscribedAsync(user.Email);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        IdentityUser? user = await userManager.GetUserAsync(User);
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            return NotFound();
        }

        await broadcast.SetUserSubscriptionAsync(user.Id, user.Email, NotifyNewPickupDates);
        await phones.SetNewsAsync(user.Id, PhoneNews);
        TempData.Success("Saved.");
        return RedirectToPage();
    }
}
