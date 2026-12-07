using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>
/// Owner-managed About page slideshow, independent of product listings. Works like the bake photo editor:
/// "Add files" puts photos in the sorter as "New" tiles; drag to arrange, tick Remove, edit descriptions,
/// then Save slideshow applies everything at once.
/// </summary>
public class GalleryModel(StoreDbContext db, ImageUploads images) : PageModel
{
    public const int MaxSlides = 20;
    public const int MaxTextLength = 300;

    /// <summary>Used when a description is left blank, so adding several photos doesn't stall on typing.</summary>
    public const string DefaultAltText = "Cinnamon rolls from Airbase Bakery";

    public string PhotoSizeLimit => images.SizeLimit;

    [BindProperty]
    public SlideshowInput Input { get; set; } = new();

    /// <summary>Slides in slideshow order (saved ones plus any added but not yet saved).</summary>
    public List<SlideTile> Tiles { get; private set; } = [];

    /// <summary>One tile in the sorter; see <see cref="PendingPhotos"/> for what <paramref name="Key"/> holds.</summary>
    public sealed record SlideTile(string Key, string ImagePath, string AltText, string? Caption, bool IsPending);

    public class SlideshowInput
    {
        public List<IFormFile> NewMedia { get; set; } = [];

        /// <summary>Tile keys in the order the owner arranged them.</summary>
        public List<string> MediaOrder { get; set; } = [];

        /// <summary>Tile keys ticked for removal.</summary>
        public List<string> RemoveMedia { get; set; } = [];

        /// <summary>Description and caption typed on each tile, by tile key.</summary>
        public Dictionary<string, SlideDetails> Details { get; set; } = [];
    }

    public class SlideDetails
    {
        public string? AltText { get; set; }
        public string? Caption { get; set; }
    }

    public async Task OnGetAsync() => Tiles = BuildTiles(await LoadSlidesAsync());

    /// <summary>"Add files": stores the chosen photos and shows them as "New" tiles. Nothing goes live until Save.</summary>
    public async Task<IActionResult> OnPostUploadAsync()
    {
        List<GalleryImage> slides = await LoadSlidesAsync();
        ModelState.Clear();
        if (await StoreUploadsAsync(slides) is { } added)
        {
            Input.MediaOrder.AddRange(added);
        }

        Tiles = BuildTiles(slides);
        return Page();
    }

    /// <summary>Save slideshow: applies the order, removals, descriptions and any new photos.</summary>
    public async Task<IActionResult> OnPostAsync()
    {
        List<GalleryImage> slides = await LoadSlidesAsync(true);
        if (Input.Details.Values.Any(d => d.AltText?.Length > MaxTextLength || d.Caption?.Length > MaxTextLength))
        {
            ModelState.AddModelError(
                string.Empty,
                $"Descriptions and captions must be under {MaxTextLength} characters.");
        }

        // Files chosen but not sent with "Add files" are still added, at the end.
        if (!ModelState.IsValid || await StoreUploadsAsync(slides) is not { } added)
        {
            Tiles = BuildTiles(slides);
            return Page();
        }

        Input.MediaOrder.AddRange(added);
        Tiles = BuildTiles(slides);

        var removedSaved = slides.Where(s => IsRemoved(PendingPhotos.KeyOf(s.Id))).ToList();
        db.GalleryImages.RemoveRange(removedSaved);

        int order = 1;
        foreach (SlideTile tile in Tiles.Where(t => !IsRemoved(t.Key)))
        {
            GalleryImage slide = tile.IsPending
                ? db.GalleryImages.Add(new GalleryImage { ImagePath = tile.ImagePath, }).Entity
                : slides.First(s => PendingPhotos.KeyOf(s.Id) == tile.Key);
            slide.AltText = string.IsNullOrWhiteSpace(tile.AltText) ? DefaultAltText : tile.AltText.Trim();
            slide.Caption = string.IsNullOrWhiteSpace(tile.Caption) ? null : tile.Caption.Trim();
            slide.SortOrder = order++;
        }

        await db.SaveChangesAsync();

        IEnumerable<string> discarded = removedSaved.Select(s => s.ImagePath)
            .Concat(Tiles.Where(t => t.IsPending && IsRemoved(t.Key)).Select(t => t.ImagePath));
        foreach (string name in discarded)
        {
            // A product could share the file (never in practice, but don't break it if so).
            if (!await db.Products.AnyAsync(p => p.ImagePath == name) &&
                !await db.ProductImages.AnyAsync(p => p.ImagePath == name))
            {
                await images.DeleteAsync(name);
            }
        }

        TempData.Success("Slideshow saved.");
        return RedirectToPage();
    }

    private Task<List<GalleryImage>> LoadSlidesAsync(bool tracked = false)
    {
        IQueryable<GalleryImage> query = tracked ? db.GalleryImages : db.GalleryImages.AsNoTracking();
        return query.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync();
    }

    private Task<List<string>?> StoreUploadsAsync(List<GalleryImage> slides) =>
        PendingPhotos.StoreAsync(
            images,
            Input.NewMedia,
            MaxSlides - BuildTiles(slides).Count(t => !IsRemoved(t.Key)),
            ModelState,
            "Input.NewMedia",
            $"The slideshow can hold up to {MaxSlides} photos. Remove some first.");

    /// <summary>Saved slides plus pending ones, in the arranged order, showing any details typed on the tiles.</summary>
    private List<SlideTile> BuildTiles(List<GalleryImage> slides)
    {
        SlideTile WithTyped(string key, string path, string alt, string? caption, bool pending)
        {
            return Input.Details.TryGetValue(key, out SlideDetails? typed)
                ? new SlideTile(key, path, typed.AltText ?? string.Empty, typed.Caption, pending)
                : new SlideTile(key, path, alt, caption, pending);
        }

        var savedPaths = slides.Select(s => s.ImagePath).ToHashSet();
        IEnumerable<SlideTile> saved = slides.Select(s => WithTyped(
            PendingPhotos.KeyOf(s.Id),
            s.ImagePath,
            s.AltText,
            s.Caption,
            false));
        IEnumerable<SlideTile> pending = PendingPhotos.PendingKeys(Input.MediaOrder, savedPaths, MaxSlides)
            .Select(k => WithTyped(k, k, string.Empty, null, true));
        return PendingPhotos.Arrange(saved.Concat(pending), t => t.Key, Input.MediaOrder);
    }

    private bool IsRemoved(string key) => Input.RemoveMedia.Contains(key);
}