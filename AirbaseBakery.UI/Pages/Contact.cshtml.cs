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
    AlertSignups signups,
    PickupScheduleService schedule,
    SiteCopyReader siteCopyReader,
    StoreConfigReader storeConfigReader,
    Conversations conversations,
    IOptions<StripeOptions> site) : PageModel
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

    /// <summary>Whether that date can be ordered for right now.</summary>
    public bool CanReserve { get; private set; }

    public class ContactInput
    {
        [Required(ErrorMessage = "Enter your name.")]
        [StringLength(200)]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your email address.")]
        [FullEmail]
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
        [FullEmail]
        [StringLength(254)]
        public string Email { get; set; } = string.Empty;
    }

    public async Task OnGetAsync()
    {
        if (User.Identity?.IsAuthenticated == true && string.IsNullOrWhiteSpace(Input.Email))
        {
            Input.Email = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity.Name ?? string.Empty;
            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            Input.Name = await db.CustomerProfiles.AsNoTracking()
                .Where(p => p.UserId == userId)
                .Select(p => p.FullName)
                .FirstOrDefaultAsync() ?? string.Empty;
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

        Conversation conversation = await conversations.StartAsync(
            Input.Name.Trim(),
            Input.Email.Trim(),
            Topics.Contains(Input.Topic) ? Input.Topic : Topics[0],
            User.FindFirstValue(ClaimTypes.NameIdentifier));
        await conversations.FromCustomerAsync(
            conversation, Input.Message, Url.EmailedLink("/Owner/Messages/Thread", new { id = conversation.Id }, site.Value));
        return RedirectToPage("/Messages/Thread", new { token = conversation.Token });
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
        TempData.Success(await signups.AddAsync(AlertSignup.Email, userId, Url)
            ? "You're subscribed! I'll email you about new pickup dates and offers."
            : AlertSignups.CheckEmail);
        return RedirectToPage();
    }

    private async Task LoadAsync()
    {
        Store = await storeConfigReader.GetAsync();
        Copy = await siteCopyReader.GetAsync();
        Questions = await db.CommonQuestions.AsNoTracking().OrderBy(q => q.SortOrder).ThenBy(q => q.Id).ToListAsync();
        List<PickupDaySnapshot> upcoming = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false);
        CanReserve = await schedule.IsTakingOrdersAsync() && upcoming.Any(p => p.IsOrderable);
        NextPickup = upcoming.FirstOrDefault(p => p.IsOrderable) ?? upcoming.FirstOrDefault();
    }
}
