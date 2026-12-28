using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>Every season at a glance. Each one is set up on its own page.</summary>
public class SeasonsModel(StoreDbContext db, SeasonalTheme looks, SeasonMessages messages, StoreCalendar calendar) : PageModel
{
    /// <param name="Dates">Its run now, or the next one.</param>
    public sealed record Row(Season Season, SeasonDates Dates, bool LookOn, SeasonMessageState Message, PromoCode? Promo);

    public bool LooksOn { get; private set; }
    public List<Row> Rows { get; private set; } = [];
    public DateOnly Today => calendar.Today;

    /// <summary>Where a season's message stands, in a few words.</summary>
    public static string Say(SeasonMessageState state, SeasonDates dates) => state switch
    {
        SeasonMessageState.Planned => $"Goes out {Format.Day(dates.Start)}",
        SeasonMessageState.Next => "Goes out this morning",
        SeasonMessageState.WaitingForPickup => "Waiting for a pickup date",
        SeasonMessageState.WaitingForShop => "Waiting for the shop to open",
        SeasonMessageState.Sent => "Sent",
        _ => "Off"
    };

    public async Task OnGetAsync()
    {
        (LooksOn, IReadOnlyList<string> off) = await looks.GetSwitchesAsync();
        DateOnly today = Today;
        SeasonCalendar seasons = await calendar.GetSeasonsAsync();
        Dictionary<string, SeasonMessageState> states = await messages.StatesAsync();
        List<PromoCode> promos = await db.PromoCodes.AsNoTracking()
            .Where(p => p.SeasonKey != null && p.IsActive && p.ExpiresOn >= today).OrderByDescending(p => p.Id).ToListAsync();
        Rows = Seasons.All
            .Select(s => new Row(s, seasons.CurrentOrNext(s, today), LooksOn && !off.Contains(s.Key), states[s.Key], promos.FirstOrDefault(p => p.SeasonKey == s.Key)))
            .OrderBy(r => r.Dates.Start)
            .ToList();
    }

    public async Task<IActionResult> OnPostAsync(bool enabled)
    {
        await looks.SetEnabledAsync(enabled);
        TempData.Success(enabled ? "The site dresses up for seasons." : "The site keeps its everyday look.");
        return RedirectToPage();
    }
}
