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
    PhoneNotices phones,
    PickupReminders reminders) : PageModel
{
    [BindProperty]
    public bool NotifyNewPickupDates { get; set; }

    /// <summary>New pickup dates and offers on their phone too, not only their own orders.</summary>
    [BindProperty]
    public bool PhoneNews { get; set; } = true;

    [BindProperty]
    public bool RemindByEmail { get; set; } = true;

    [BindProperty]
    public bool RemindByPhone { get; set; } = true;

    [BindProperty]
    public int? TwoDaysBeforeHour { get; set; }

    [BindProperty]
    public int? DayBeforeHour { get; set; }

    [BindProperty]
    public int? SameDayHour { get; set; }

    public IEnumerable<(string Field, string Label, int Days, int? Chosen)> ReminderRows =>
    [
        (nameof(TwoDaysBeforeHour), "2 days before", 2, TwoDaysBeforeHour),
        (nameof(DayBeforeHour), "The day before", 1, DayBeforeHour),
        (nameof(SameDayHour), "That morning", 0, SameDayHour)
    ];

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
        NotifyNewPickupDates = await broadcast.IsSubscribedAsync(user.Email);
        PickupReminderChoice choice = await reminders.ChoiceAsync(user.Id);
        (TwoDaysBeforeHour, DayBeforeHour, SameDayHour) = (choice.TwoDaysBeforeHour, choice.DayBeforeHour, choice.SameDayHour);
        (RemindByEmail, RemindByPhone) = (choice.ByEmail, choice.ByPhone);
        PhoneNews = Devices.Count > 0 ? Devices.Any(d => d.WantsNews) : choice.NewsByPhone;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        IdentityUser? user = await userManager.GetUserAsync(User);
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            return NotFound();
        }

        var choice = new PickupReminderChoice
        {
            UserId = user.Id, TwoDaysBeforeHour = TwoDaysBeforeHour, DayBeforeHour = DayBeforeHour, SameDayHour = SameDayHour,
            ByEmail = RemindByEmail, ByPhone = RemindByPhone, NewsByPhone = PhoneNews
        };
        if (!ModelState.IsValid || !choice.IsValid)
        {
            return BadRequest();
        }

        await reminders.SaveAsync(choice);
        await broadcast.SetUserSubscriptionAsync(user.Id, user.Email, NotifyNewPickupDates);
        await phones.SetNewsAsync(user.Id, PhoneNews);
        TempData.Success("Saved.");
        return RedirectToPage();
    }
}
