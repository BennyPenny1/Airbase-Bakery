using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>Owner-managed homepage slideshow, independent of product listings.</summary>
public class GalleryModel(StoreDbContext db, ImageUploads images) : PageModel
{
    public const int MaxSlides = 20;
    public List<GalleryImage> Slides { get; private set; } = [];
    [BindProperty] public SlideInput Input { get; set; } = new();

    public class SlideInput
    {
        [Required(ErrorMessage = "Choose a photo.")] public IFormFile? Image { get; set; }
        [Required(ErrorMessage = "Describe the photo for visitors who can't see it."), StringLength(300), Display(Name = "Photo description")]
        public string AltText { get; set; } = "";
        [StringLength(300), Display(Name = "Caption (optional)")]
        public string? Caption { get; set; }
    }

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostUploadAsync()
    {
        if (await db.GalleryImages.CountAsync() >= MaxSlides) ModelState.AddModelError("", $"The slideshow can hold up to {MaxSlides} photos. Remove one first.");
        if (!ModelState.IsValid) { await LoadAsync(); return Page(); }
        string name;
        try
        {
            await using var stream = Input.Image!.OpenReadStream();
            name = await images.SaveAsync(stream, Input.Image.Length);
        }
        catch (InvalidDataException ex)
        {
            ModelState.AddModelError("Input.Image", ex.Message);
            await LoadAsync();
            return Page();
        }
        var next = (await db.GalleryImages.MaxAsync(x => (int?)x.SortOrder) ?? 0) + 1;
        db.GalleryImages.Add(new GalleryImage { ImagePath = name, AltText = Input.AltText.Trim(), Caption = string.IsNullOrWhiteSpace(Input.Caption) ? null : Input.Caption.Trim(), SortOrder = next });
        await db.SaveChangesAsync();
        TempData.Success("Photo added to the homepage slideshow.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostMoveAsync(int id, int direction)
    {
        var slides = await db.GalleryImages.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync();
        var index = slides.FindIndex(x => x.Id == id);
        if (index < 0) return NotFound();
        var target = index + Math.Sign(direction);
        if (target >= 0 && target < slides.Count)
        {
            (slides[index], slides[target]) = (slides[target], slides[index]);
            for (var i = 0; i < slides.Count; i++) slides[i].SortOrder = i + 1;
            await db.SaveChangesAsync();
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostUpdateAsync(int id, string altText, string? caption)
    {
        var slide = await db.GalleryImages.FindAsync(id);
        if (slide is null) return NotFound();
        if (string.IsNullOrWhiteSpace(altText) || altText.Length > 300 || caption?.Length > 300)
        {
            TempData.Error("Photo descriptions are required and must be under 300 characters.");
            return RedirectToPage();
        }
        slide.AltText = altText.Trim();
        slide.Caption = string.IsNullOrWhiteSpace(caption) ? null : caption.Trim();
        await db.SaveChangesAsync();
        TempData.Success("Photo details saved.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var slide = await db.GalleryImages.FindAsync(id);
        if (slide is null) return NotFound();
        db.GalleryImages.Remove(slide);
        await db.SaveChangesAsync();
        if (!await db.Products.AnyAsync(p => p.ImagePath == slide.ImagePath)) await images.DeleteAsync(slide.ImagePath);
        TempData.Success("Photo removed from the slideshow.");
        return RedirectToPage();
    }

    private async Task LoadAsync() => Slides = await db.GalleryImages.AsNoTracking().OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync();
}
