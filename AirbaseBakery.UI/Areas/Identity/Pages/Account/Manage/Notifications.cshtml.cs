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
    PickupBroadcastService broadcast) : PageModel
{
    [BindProperty]
    public bool NotifyNewPickupDates { get; set; }

    public string UserEmail { get; private set; } = string.Empty;

    public async Task<IActionResult> OnGetAsync()
    {
        IdentityUser? user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return NotFound();
        }

        UserEmail = user.Email ?? string.Empty;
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
        TempData.Success(NotifyNewPickupDates
            ? "You're subscribed to new pickup date email alerts."
            : "You've been unsubscribed from pickup date alerts.");
        return RedirectToPage();
    }
}
