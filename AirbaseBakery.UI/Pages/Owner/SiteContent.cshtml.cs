using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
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
    ImageUploads images,
    IOptions<PrivacyOptions> privacyOptions) : PageModel
{
    public sealed record PhotoChoice(string ImagePath, string Label);

    public class SitePhotosInput
    {
        public IFormFile? HeroUpload { get; set; }
        public string? HeroPick { get; set; }
        public bool RemoveHero { get; set; }

        public IFormFile? DropUpload { get; set; }
        public string? DropPick { get; set; }
        public bool RemoveDrop { get; set; }

        public IFormFile? AboutUpload { get; set; }
        public string? AboutPick { get; set; }
        public bool RemoveAbout { get; set; }

        public IFormFile? AboutPageUpload { get; set; }
        public string? AboutPagePick { get; set; }
        public bool RemoveAboutPage { get; set; }
    }

    public SiteCopy Copy { get; private set; } = new();
    public List<Testimonial> Testimonials { get; private set; } = [];
    public List<PhotoChoice> CatalogPhotoChoices { get; private set; } = [];
    public DateOnly PrivacyLastUpdated { get; private set; }
    public string PhotoSizeLimit => images.SizeLimit;

    [BindProperty]
    public SitePhotosInput Photos { get; set; } = new();

    public async Task OnGetAsync()
    {
        Copy = await reader.GetAsync();
        await LoadMetaAsync();
    }

    public async Task<IActionResult> OnPostPhotosAsync()
    {
        SiteCopy? existing = await db.SiteCopy.FindAsync(SiteCopy.SettingsId);
        if (existing is null)
        {
            existing = new SiteCopy { Id = SiteCopy.SettingsId };
            db.SiteCopy.Add(existing);
        }

        var oldPathsToConsider = new List<string>();
        var newlySaved = new List<string>();

        async Task<bool> ApplySlotAsync(
            IFormFile? upload,
            string? picked,
            bool remove,
            string? currentPath,
            Action<string?> assign,
            string fieldKey)
        {
            if (upload is { Length: > 0 })
            {
                try
                {
                    await using Stream stream = upload.OpenReadStream();
                    string saved = await images.SaveAsync(stream, upload.Length, HttpContext.RequestAborted);
                    newlySaved.Add(saved);
                    if (!string.IsNullOrWhiteSpace(currentPath) && currentPath != saved)
                    {
                        oldPathsToConsider.Add(currentPath);
                    }

                    assign(saved);
                }
                catch (InvalidDataException ex)
                {
                    ModelState.AddModelError(fieldKey, ex.Message);
                    return false;
                }
            }
            else if (remove)
            {
                if (!string.IsNullOrWhiteSpace(currentPath))
                {
                    oldPathsToConsider.Add(currentPath);
                }

                assign(null);
            }
            else if (!string.IsNullOrWhiteSpace(picked) && ImageUploads.IsValidName(picked.Trim()))
            {
                string cleanPick = picked.Trim();
                if (!string.IsNullOrWhiteSpace(currentPath) && currentPath != cleanPick)
                {
                    oldPathsToConsider.Add(currentPath);
                }

                assign(cleanPick);
            }

            return true;
        }

        bool okHero = await ApplySlotAsync(Photos.HeroUpload, Photos.HeroPick, Photos.RemoveHero, existing.HeroPhotoPath, p => existing.HeroPhotoPath = p, "Photos.HeroUpload");
        bool okDrop = await ApplySlotAsync(Photos.DropUpload, Photos.DropPick, Photos.RemoveDrop, existing.DropAlertsPhotoPath, p => existing.DropAlertsPhotoPath = p, "Photos.DropUpload");
        bool okAbout = await ApplySlotAsync(Photos.AboutUpload, Photos.AboutPick, Photos.RemoveAbout, existing.AboutPhotoPath, p => existing.AboutPhotoPath = p, "Photos.AboutUpload");
        bool okAboutPage = await ApplySlotAsync(Photos.AboutPageUpload, Photos.AboutPagePick, Photos.RemoveAboutPage, existing.AboutPagePhotoPath, p => existing.AboutPagePhotoPath = p, "Photos.AboutPageUpload");

        if (!okHero || !okDrop || !okAbout || !okAboutPage)
        {
            foreach (string tmp in newlySaved)
            {
                await images.DeleteAsync(tmp);
            }

            Copy = existing;
            await LoadMetaAsync();
            return Page();
        }

        await db.SaveChangesAsync();

        // Only delete old image files if no other slot or product still references them.
        foreach (string old in oldPathsToConsider.Distinct())
        {
            bool stillUsedInCopy = existing.HeroPhotoPath == old ||
                                   existing.DropAlertsPhotoPath == old ||
                                   existing.AboutPhotoPath == old ||
                                   existing.AboutPagePhotoPath == old;
            if (stillUsedInCopy) continue;

            bool stillUsedInProducts = await db.Products.AnyAsync(p => p.ImagePath == old || p.TopDownImagePath == old) ||
                                       await db.ProductImages.AnyAsync(i => i.ImagePath == old);
            if (!stillUsedInProducts)
            {
                await images.DeleteAsync(old);
            }
        }

        TempData.Success("Homepage photos saved.");
        return RedirectToPage(null, null, null, "site-photos");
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
            // Preserve saved storefront photo paths when updating written copy.
            input.HeroPhotoPath = existing.HeroPhotoPath;
            input.DropAlertsPhotoPath = existing.DropAlertsPhotoPath;
            input.AboutPhotoPath = existing.AboutPhotoPath;
            input.AboutPagePhotoPath = existing.AboutPagePhotoPath;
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

        List<Product> products = await db.Products.AsNoTracking()
            .OrderBy(p => p.Name)
            .ToListAsync();

        var choices = new List<PhotoChoice>();
        foreach (Product p in products)
        {
            if (!string.IsNullOrWhiteSpace(p.ImagePath) && choices.All(c => c.ImagePath != p.ImagePath))
            {
                choices.Add(new PhotoChoice(p.ImagePath, p.Name));
            }

            if (!string.IsNullOrWhiteSpace(p.TopDownImagePath) && choices.All(c => c.ImagePath != p.TopDownImagePath))
            {
                choices.Add(new PhotoChoice(p.TopDownImagePath, $"{p.Name} (top-down)"));
            }
        }
        CatalogPhotoChoices = choices;
    }

    private RedirectToPageResult RedirectToTestimonials() => RedirectToPage(null, null, null, "testimonials");
}
