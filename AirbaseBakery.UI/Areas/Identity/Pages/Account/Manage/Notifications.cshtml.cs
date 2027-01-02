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

    /// <summary>The list of reminders, one value a row in each. A form without the list leaves the times alone.</summary>
    [BindProperty]
    public bool HasReminderList { get; set; }

    [BindProperty]
    public List<int> RemindDay { get; set; } = [];

    /// <summary>For a reminder on an earlier day.</summary>
    [BindProperty]
    public List<TimeOnly> RemindTime { get; set; } = [];

    /// <summary>How long before pickup starts, for one on the day itself.</summary>
    [BindProperty]
    public List<int> RemindHours { get; set; } = [];

    [BindProperty]
    public List<int> RemindMinutes { get; set; } = [];

    public IReadOnlyList<ReminderTime> Times { get; private set; } = [];

    public bool PhonesConfigured => phones.IsConfigured;
    public IReadOnlyList<PushDevice> Devices { get; private set; } = [];

    public string UserEmail { get; private set; } = string.Empty;

    /// <summary>They pressed Unsubscribe in an email, which stops hand-picked offers too.</summary>
    public bool Unsubscribed { get; private set; }

    /// <summary>They want news by email, but haven't confirmed their address.</summary>
    public bool NewsWaits { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        IdentityUser? user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return NotFound();
        }

        UserEmail = user.Email ?? string.Empty;
        Devices = await phones.DevicesAsync(user.Id);
        PickupReminderChoice choice = await reminders.ChoiceAsync(user.Id);
        NewsWaits = choice.NewsOnceConfirmed == true;
        NotifyNewPickupDates = choice.NewsOnceConfirmed ?? await broadcast.IsSubscribedAsync(user);
        Unsubscribed = user.EmailConfirmed && !NotifyNewPickupDates && await broadcast.HasUnsubscribedAsync(user.Email);
        Times = PickupReminders.InOrder(choice.Times).ToList();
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

        if (RemindTime.Count != RemindDay.Count || RemindHours.Count != RemindDay.Count || RemindMinutes.Count != RemindDay.Count)
        {
            return BadRequest();
        }

        List<ReminderTime> times = HasReminderList
            ? RemindDay.Select((day, i) => new ReminderTime(day, day == 0 ? RemindHours[i] * 60 + RemindMinutes[i] : RemindTime[i].Hour * 60 + RemindTime[i].Minute)).Distinct().ToList()
            : (await reminders.ChoiceAsync(user.Id)).Times;
        var choice = new PickupReminderChoice
        {
            UserId = user.Id, Times = times, ByEmail = RemindByEmail, NewsByPhone = PhoneNews,
            ByPhone = phones.IsConfigured ? RemindByPhone : RemindByEmail // there is only the email box to go by
        };
        if (!ModelState.IsValid || !choice.IsValid)
        {
            return BadRequest();
        }

        await reminders.SaveAsync(choice);
        await broadcast.SetUserSubscriptionAsync(user, NotifyNewPickupDates);
        await phones.SetNewsAsync(user.Id, PhoneNews);
        TempData.Success("Saved.");
        return RedirectToPage();
    }
}
