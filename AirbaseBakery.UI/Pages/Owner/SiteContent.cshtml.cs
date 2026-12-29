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

    public SiteCopy Copy { get; private set; } = new();
    public List<Testimonial> Testimonials { get; private set; } = [];
    public List<CommonQuestion> Questions { get; private set; } = [];
    public List<PhotoChoice> CatalogPhotoChoices { get; private set; } = [];
    public DateOnly PrivacyLastUpdated { get; private set; }
    public string PhotoSizeLimit => images.SizeLimit;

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

        async Task<bool> ApplyAsync(SitePhotoSpot spot)
        {
            string? currentPath = spot.Get(existing);
            string? next = currentPath;
            string fieldKey = $"Photos.{spot.Field}Upload";
            string? picked = Request.Form[$"Photos.{spot.Field}Pick"].ToString().TrimToNull();
            if (Request.Form.Files.GetFile(fieldKey) is { Length: > 0 } upload)
            {
                try
                {
                    newlySaved.Add(next = await images.SaveFramedAsync(upload, Request.Form.Files, HttpContext.RequestAborted));
                }
                catch (InvalidDataException ex)
                {
                    ModelState.AddModelError(fieldKey, ex.Message);
                    return false;
                }
            }
            else if (Request.Form[$"Photos.Remove{spot.Field}"].Contains("true"))
            {
                next = null;
            }
            else if (picked is not null && ImageUploads.IsValidName(picked))
            {
                next = picked;
            }

            if (currentPath is not null && currentPath != next)
            {
                oldPathsToConsider.Add(currentPath);
            }

            spot.Set(existing, next);
            return true;
        }

        bool ok = true;
        foreach (SitePhotoSpot spot in SiteCopy.PhotoSpots)
        {
            ok &= await ApplyAsync(spot);
        }

        if (!ok)
        {
            foreach (string tmp in newlySaved)
            {
                await images.DeleteAsync(tmp);
            }

            Copy = await reader.GetAsync();
            await LoadMetaAsync();
            return Page();
        }

        await db.SaveChangesAsync();

        await images.DeleteUnusedAsync(db, oldPathsToConsider);

        TempData.Success("Photos saved.");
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
            StoreSettings settings = await db.SettingsForEditAsync();

            settings.PrivacyLastUpdated = updated;
        }

        await db.SaveChangesAsync();
        TempData.Success("Wording saved.");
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
            if (existing is not { OrderId: null }) // a customer's own words are theirs to write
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

    /// <summary>Puts a customer's review on the homepage. Removing it takes it off again.</summary>
    public async Task<IActionResult> OnPostApproveReviewAsync(int id)
    {
        Testimonial? review = await db.Testimonials.FindAsync(id);
        if (review is null)
        {
            return NotFound();
        }

        review.IsApproved = true;
        await db.SaveChangesAsync();
        TempData.Success("Approved. The homepage shows one review at a time.");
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

    public async Task<IActionResult> OnPostReorderQuestionsAsync(int[] ids)
    {
        Dictionary<int, CommonQuestion> questions = await db.CommonQuestions.ToDictionaryAsync(q => q.Id);
        if (ids.Length != questions.Count || !questions.Keys.ToHashSet().SetEquals(ids))
        {
            return new ConflictResult(); // the page says it didn't save
        }

        for (int i = 0; i < ids.Length; i++)
        {
            questions[ids[i]].SortOrder = i + 1;
        }

        await db.SaveChangesAsync();
        return new NoContentResult();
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
        Testimonials = await db.Testimonials.AsNoTracking().OrderBy(t => t.IsApproved).ThenByDescending(t => t.Id).ToListAsync();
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
                choices.Add(new PhotoChoice(p.TopDownImagePath, $"{p.Name}, from above"));
            }
        }
        CatalogPhotoChoices = choices;
    }

    private RedirectToPageResult RedirectToQuestions() => RedirectToPage(null, null, null, "questions");

    private RedirectToPageResult RedirectToTestimonials() => RedirectToPage(null, null, null, "testimonials");
}
