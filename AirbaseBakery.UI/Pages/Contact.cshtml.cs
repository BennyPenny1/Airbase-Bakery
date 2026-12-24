using System.ComponentModel.DataAnnotations;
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

namespace AirbaseBakery.UI.Pages;

public class ContactModel(
    StoreDbContext db,
    PickupBroadcastService broadcast,
    PickupScheduleService schedule,
    SiteCopyReader siteCopyReader,
    StoreConfigReader storeConfigReader,
    TimeProvider clock) : PageModel
{
    public static readonly IReadOnlyList<string> Topics =
    [
        "General question",
        "Pickup dates & availability",
        "Allergens & ingredients",
        "Delivery or short-notice request",
        "Events, squadrons & large orders",
        "Existing order question"
    ];

    [BindProperty]
    public ContactInput Input { get; set; } = new();

    [BindProperty]
    public AlertSignupInput AlertSignup { get; set; } = new();

    public ResolvedStoreConfig Store { get; private set; } = null!;
    public SiteCopy Copy { get; private set; } = new();
    public List<CommonQuestion> Questions { get; private set; } = [];
    public PickupDaySnapshot? NextPickup { get; private set; }
    public bool MessageSent { get; private set; }

    public class ContactInput
    {
        [Required(ErrorMessage = "Enter your name.")]
        [StringLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your email address.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        [StringLength(254)]
        public string Email { get; set; } = string.Empty;

        [Required]
        [StringLength(120)]
        public string Topic { get; set; } = Topics[0];

        [Required(ErrorMessage = "Write your message.")]
        [StringLength(4000)]
        public string Message { get; set; } = string.Empty;
    }

    public class AlertSignupInput
    {
        [Required(ErrorMessage = "Enter your email address.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        [StringLength(254)]
        public string Email { get; set; } = string.Empty;
    }

    public async Task OnGetAsync(bool sent = false)
    {
        MessageSent = sent;
        if (User.Identity?.IsAuthenticated == true && string.IsNullOrWhiteSpace(Input.Email))
        {
            Input.Email = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity.Name ?? string.Empty;
        }

        await LoadAsync();
    }

    public async Task<IActionResult> OnPostSendMessageAsync()
    {
        ModelState.Clear();
        TryValidateModel(Input, nameof(Input));
        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        var message = new ContactMessage
        {
            Name = Input.Name.Trim(),
            Email = Input.Email.Trim(),
            Topic = Topics.Contains(Input.Topic) ? Input.Topic : Topics[0],
            Message = Input.Message.Trim(),
            CreatedAt = clock.GetUtcNow()
        };

        await broadcast.SendContactNotificationAsync(message);
        TempData.Success("Message received! I'll get back to you as soon as I'm out of the kitchen.");
        return RedirectToPage(new { sent = true });
    }

    public async Task<IActionResult> OnPostSubscribeAlertsAsync()
    {
        ModelState.Clear();
        TryValidateModel(AlertSignup, nameof(AlertSignup));
        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        string? userId = User.Identity?.IsAuthenticated == true ? User.FindFirstValue(ClaimTypes.NameIdentifier) : null;
        await broadcast.SubscribeAsync(AlertSignup.Email, userId);
        TempData.Success("You're subscribed! We'll email you whenever a new pickup date opens.");
        return RedirectToPage();
    }

    private void ClearPrefix(string prefix)
    {
        foreach (string key in ModelState.Keys.Where(k =>
                     k.Equals(prefix, StringComparison.Ordinal) ||
                     k.StartsWith(prefix + ".", StringComparison.Ordinal)).ToList())
        {
            ModelState.Remove(key);
        }
    }

    private async Task LoadAsync()
    {
        Store = await storeConfigReader.GetAsync();
        Copy = await siteCopyReader.GetAsync();
        Questions = await db.CommonQuestions.AsNoTracking().OrderBy(q => q.SortOrder).ThenBy(q => q.Id).ToListAsync();
        List<PickupDaySnapshot> upcoming = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false);
        NextPickup = upcoming.FirstOrDefault(p => p.IsOrderable) ?? upcoming.FirstOrDefault();
    }
}
