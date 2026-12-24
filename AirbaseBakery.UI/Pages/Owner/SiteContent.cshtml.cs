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
    public List<CommonQuestion> Questions { get; private set; } = [];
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
        SiteCopy existing = await reader.GetForEditAsync();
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
        if (!ModelState.IsValid)
        {
            Copy = await reader.GetAsync();
            await LoadMetaAsync();
            return Page();
        }

        SiteCopy existing = await reader.GetForEditAsync();
        foreach (SiteCopyField field in SiteCopyField.All.Values)
        {
            field.Set(existing, field.Get(input));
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

    public async Task<IActionResult> OnPostQuestionAsync(int id, CommonQuestion input)
    {
        if (!ModelState.IsValid)
        {
            TempData.Error("Enter a question up to 200 characters and an answer up to 2,000 characters.");
            return RedirectToQuestions();
        }

        CommonQuestion? question;
        if (id == 0)
        {
            int last = await db.CommonQuestions.MaxAsync(q => (int?)q.SortOrder) ?? 0;
            question = db.CommonQuestions.Add(new CommonQuestion { SortOrder = last + 1 }).Entity;
        }
        else
        {
            question = await db.CommonQuestions.FindAsync(id);
            if (question is null)
            {
                return NotFound();
            }
        }

        question.Question = input.Question.Trim();
        question.Answer = input.Answer.Trim();
        await db.SaveChangesAsync();
        TempData.Success("Question saved.");
        return RedirectToQuestions();
    }

    public async Task<IActionResult> OnPostMoveQuestionUpAsync(int id)
    {
        List<CommonQuestion> questions = await db.CommonQuestions.OrderBy(q => q.SortOrder).ThenBy(q => q.Id).ToListAsync();
        int index = questions.FindIndex(q => q.Id == id);
        if (index < 0)
        {
            return NotFound();
        }

        if (index > 0)
        {
            (questions[index - 1], questions[index]) = (questions[index], questions[index - 1]);
            for (int i = 0; i < questions.Count; i++)
            {
                questions[i].SortOrder = i + 1;
            }

            await db.SaveChangesAsync();
        }

        return RedirectToQuestions();
    }

    public async Task<IActionResult> OnPostDeleteQuestionAsync(int id)
    {
        CommonQuestion? question = await db.CommonQuestions.FindAsync(id);
        if (question is null)
        {
            return NotFound();
        }

        db.CommonQuestions.Remove(question);
        await db.SaveChangesAsync();
        TempData.Success("Question removed.");
        return RedirectToQuestions();
    }

    private async Task LoadMetaAsync()
    {
        Questions = await db.CommonQuestions.AsNoTracking().OrderBy(q => q.SortOrder).ThenBy(q => q.Id).ToListAsync();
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

    private RedirectToPageResult RedirectToQuestions() => RedirectToPage(null, null, null, "questions");

    private RedirectToPageResult RedirectToTestimonials() => RedirectToPage(null, null, null, "testimonials");
}
