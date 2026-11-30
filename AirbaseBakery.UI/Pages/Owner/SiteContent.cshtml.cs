using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class SiteContentModel(StoreDbContext db, SiteCopyReader reader) : PageModel
{
    public SiteCopy Copy { get; private set; } = new();
    public List<Testimonial> Testimonials { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Copy = await reader.GetAsync();
        await LoadTestimonialsAsync();
    }

    public async Task<IActionResult> OnPostCopyAsync([Bind(Prefix = nameof(Copy))] SiteCopy input)
    {
        input.Id = SiteCopy.SettingsId;
        if (!ModelState.IsValid)
        {
            Copy = input;
            await LoadTestimonialsAsync();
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

        await db.SaveChangesAsync();
        TempData.Success("Site copy saved.");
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
            db.Testimonials.Add(new Testimonial { Quote = input.Quote.Trim(), Attribution = input.Attribution?.Trim() });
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

    private async Task LoadTestimonialsAsync() =>
        Testimonials = await db.Testimonials.AsNoTracking().OrderBy(t => t.Id).ToListAsync();

    private RedirectToPageResult RedirectToTestimonials() =>
        RedirectToPage(pageName: null, pageHandler: null, routeValues: null, fragment: "testimonials");
}
