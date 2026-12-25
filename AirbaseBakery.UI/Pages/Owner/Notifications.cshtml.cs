using System.Security.Claims;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>What the site tells the owner, and whether by email, on their phone or both.</summary>
public class NotificationsModel(StoreDbContext db, PhoneNotices phones, IOptions<EmailOptions> email) : PageModel
{
    /// <summary>Keys of the <see cref="OwnerNotices"/> that are ticked.</summary>
    [BindProperty]
    public List<string> Email { get; set; } = [];

    [BindProperty]
    public List<string> Phone { get; set; } = [];

    /// <summary>Where the site emails the owner. Null when email isn't set up.</summary>
    public string? Inbox => string.IsNullOrWhiteSpace(email.Value.Provider) ? null : email.Value.Owner.TrimToNull();

    public bool PhonesConfigured => phones.IsConfigured;
    public IReadOnlyList<PushDevice> Devices { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Devices = await phones.DevicesAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        foreach (OwnerNotice notice in OwnerNotices.All)
        {
            (bool byEmail, bool byPhone) = await phones.ChoiceAsync(notice);
            if (byEmail)
            {
                Email.Add(notice.Key);
            }

            if (byPhone)
            {
                Phone.Add(notice.Key);
            }
        }
    }

    public async Task<IActionResult> OnPostAsync()
    {
        StoreSettings? settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync();
        if (settings is null)
        {
            db.StoreSettings.Add(settings = new StoreSettings { MinimumNoticeDays = StoreCalendar.DefaultNoticeDays });
        }

        settings.OwnerEmailNotices = Known(Email);
        if (PhonesConfigured) // otherwise the boxes are switched off, and would all count as unticked
        {
            settings.OwnerPhoneNotices = Known(Phone);
        }

        await db.SaveChangesAsync();
        TempData.Success("Saved.");
        return RedirectToPage();
    }

    private static List<string> Known(List<string> ticked) =>
        OwnerNotices.All.Where(n => ticked.Contains(n.Key)).Select(n => n.Key).ToList();
}
