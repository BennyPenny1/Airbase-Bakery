using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class CalendarModel(StoreDbContext db, StoreCalendar calendar) : PageModel
{
    private const int MaxRangeDays = 120;

    [BindProperty, Range(0, 365, ErrorMessage = "Notice must be between 0 and 365 days.")] public int NoticeDays { get; set; }
    [BindProperty] public DateOnly? From { get; set; }
    [BindProperty] public DateOnly? To { get; set; }
    public List<BlockedDate> BlockedDates { get; private set; } = [];
    public DateOnly Today { get; private set; }

    public async Task OnGetAsync()
    {
        NoticeDays = await calendar.GetNoticeDaysAsync();
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostNoticeAsync()
    {
        ModelState.Remove(nameof(From));
        ModelState.Remove(nameof(To));
        if (!ModelState.IsValid) { await LoadAsync(); return Page(); }
        await calendar.SetNoticeDaysAsync(NoticeDays);
        TempData.Success($"Customers now need to order at least {NoticeDays} days ahead.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostBlockAsync()
    {
        ModelState.Remove(nameof(NoticeDays));
        var to = To ?? From;
        if (From is null) ModelState.AddModelError(nameof(From), "Choose a date.");
        else if (to < From) ModelState.AddModelError(nameof(To), "The end date must be on or after the start date.");
        else if (to!.Value.DayNumber - From.Value.DayNumber >= MaxRangeDays) ModelState.AddModelError(nameof(To), $"Block at most {MaxRangeDays} days at a time.");
        if (!ModelState.IsValid) { NoticeDays = await calendar.GetNoticeDaysAsync(); await LoadAsync(); return Page(); }

        var days = Enumerable.Range(0, to!.Value.DayNumber - From!.Value.DayNumber + 1).Select(i => From.Value.AddDays(i)).ToList();
        var existing = await db.BlockedDates.Where(d => days.Contains(d.Date)).Select(d => d.Date).ToListAsync();
        db.BlockedDates.AddRange(days.Except(existing).Select(d => new BlockedDate { Date = d }));
        await db.SaveChangesAsync();
        TempData.Success(days.Count == 1 ? $"{Format.LongDate(days[0])} is now closed for pickups." : $"{days.Count} days closed for pickups.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReopenAsync(int id)
    {
        var date = await db.BlockedDates.FindAsync(id);
        if (date is null) return NotFound();
        db.BlockedDates.Remove(date);
        await db.SaveChangesAsync();
        TempData.Success($"{Format.LongDate(date.Date)} is open for pickups again.");
        return RedirectToPage();
    }

    private async Task LoadAsync()
    {
        Today = calendar.Today;
        BlockedDates = await db.BlockedDates.AsNoTracking().Where(d => d.Date >= Today).OrderBy(d => d.Date).ToListAsync();
    }
}
