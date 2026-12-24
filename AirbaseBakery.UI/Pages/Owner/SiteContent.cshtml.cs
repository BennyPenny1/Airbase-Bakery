using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Pages.Owner;

public class SiteContentModel(
    StoreDbContext db,
    SiteCopyReader reader,
    StoreConfigReader storeConfig,
    IOptions<PrivacyOptions> privacyOptions) : PageModel
{
    public SiteCopy Copy { get; private set; } = new();
    public List<Testimonial> Testimonials { get; private set; } = [];
    public DateOnly PrivacyLastUpdated { get; private set; }

    public async Task OnGetAsync()
    {
        Copy = await reader.GetAsync();
        await LoadMetaAsync();
    }

    public async Task<IActionResult> OnPostCopyAsync(
        [Bind(Prefix = nameof(Copy))] SiteCopy input,
        DateOnly? privacyLastUpdated)
    {
        input.Id = SiteCopy.SettingsId;
        if (!ModelState.IsValid)
        {
            Copy = input;
            await LoadMetaAsync();
            return Page();
        }

        SiteCopy? existing = await db.SiteCopy.FindAsync(SiteCopy.SettingsId);
        if (existing is null)
        {
            db.SiteCopy.Add(input);
        }
        else
        {
            db.Entry(existing).CurrentValues.SetValues(input);
        }

        if (privacyLastUpdated is { } updated)
        {
            StoreSettings? settings = await db.StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync();
            if (settings is null)
            {
                settings = new StoreSettings { MinimumNoticeDays = StoreCalendar.DefaultNoticeDays };
                db.StoreSettings.Add(settings);
            }

            settings.PrivacyLastUpdated = updated;
        }

        await db.SaveChangesAsync();
        TempData.Success("Site copy and privacy date saved.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostTestimonialAsync(int id, Testimonial input)
    {
        if (!ModelState.IsValid)
        {
            TempData.Error("Enter a quote up to 1,000 characters and an optional name up to 120 characters.");
            return RedirectToTestimonials();
        }

        if (id == 0)
        {
            db.Testimonials.Add(
                new Testimonial { Quote = input.Quote.Trim(), Attribution = input.Attribution?.Trim(), });
        }
        else
        {
            Testimonial? existing = await db.Testimonials.FindAsync(id);
            if (existing is null)
            {
                return NotFound();
            }

            existing.Quote = input.Quote.Trim();
            existing.Attribution = input.Attribution?.Trim();
        }

        await db.SaveChangesAsync();
        TempData.Success("Testimonial saved.");
        return RedirectToTestimonials();
    }

    public async Task<IActionResult> OnPostDeleteTestimonialAsync(int id)
    {
        Testimonial? testimonial = await db.Testimonials.FindAsync(id);
        if (testimonial is null)
        {
            return NotFound();
        }

        db.Testimonials.Remove(testimonial);
        await db.SaveChangesAsync();
        TempData.Success("Testimonial removed.");
        return RedirectToTestimonials();
    }

    private async Task LoadMetaAsync()
    {
        Testimonials = await db.Testimonials.AsNoTracking().OrderBy(t => t.Id).ToListAsync();
        ResolvedStoreConfig cfg = await storeConfig.GetAsync();
        PrivacyLastUpdated = cfg.PrivacyLastUpdated ?? DateOnly.FromDateTime(privacyOptions.Value.LastUpdated);
    }

    private RedirectToPageResult RedirectToTestimonials() => RedirectToPage(null, null, null, "testimonials");
}