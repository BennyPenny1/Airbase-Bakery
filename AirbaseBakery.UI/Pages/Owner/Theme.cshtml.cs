using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class ThemeModel(
    StoreDbContext db,
    SiteThemeReader themeReader,
    ImageUploads images,
    SeasonalTheme seasonalTheme,
    StoreCalendar calendar,
    TimeProvider clock) : PageModel
{
    [BindProperty]
    public ThemeInput Input { get; set; } = new();

    public ResolvedTheme CurrentTheme { get; private set; } = null!;
    public IReadOnlyList<SitePalette> Palettes { get; private set; } = [];
    public string PhotoSizeLimit => images.SizeLimit;
    public DateOnly Today => calendar.Today;
    public bool SeasonalThemeEnabled { get; private set; }
    /// <summary>The promo made for each season's next run, by season.</summary>
    public Dictionary<string, PromoCode> SeasonPromos { get; private set; } = [];
    public IReadOnlyList<string> DisabledSeasonKeys { get; private set; } = [];

    public bool IsInUse(SitePalette palette) => palette.LooksLike(CurrentTheme.Palette);

    /// <summary>The owner's own palettes can be deleted; the built-in ones can't.</summary>
    public static int? SavedId(SitePalette palette) =>
        palette.Key.StartsWith("saved-", StringComparison.Ordinal) ? int.Parse(palette.Key["saved-".Length..]) : null;

    public class ThemeInput
    {
        [StringLength(80)]
        [Display(Name = "Name")]
        public string? PaletteName { get; set; }

        [Required] public string PrimaryColor { get; set; } = SitePalette.Default.Primary;
        [Required] public string SurfaceColor { get; set; } = SitePalette.Default.Surface;
        [Required] public string AccentColor { get; set; } = SitePalette.Default.Accent;

        public IFormFile? LogoFile { get; set; }
        public bool RemoveLogo { get; set; }

        public IFormFile? WideLogoFile { get; set; }
        public bool RemoveWideLogo { get; set; }

        public IFormFile? FaviconFile { get; set; }
        public bool RemoveFavicon { get; set; }

        public SitePalette ToPalette() => new(
            string.Empty,
            (PaletteName ?? string.Empty).Trim(),
            SitePalette.Canonical(PrimaryColor),
            SitePalette.Canonical(SurfaceColor),
            SitePalette.Canonical(AccentColor));
    }

    public async Task OnGetAsync()
    {
        await LoadStateAsync();
        Input = new ThemeInput
        {
            PrimaryColor = CurrentTheme.Palette.Primary,
            SurfaceColor = CurrentTheme.Palette.Surface,
            AccentColor = CurrentTheme.Palette.Accent
        };
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        ValidateColors();
        string? newLogo = await TryUploadAsync(Input.LogoFile, "Input.LogoFile");
        string? newWide = await TryUploadAsync(Input.WideLogoFile, "Input.WideLogoFile");
        string? newFavicon = await TryUploadAsync(Input.FaviconFile, "Input.FaviconFile");
        if (!ModelState.IsValid)
        {
            await DeleteAllAsync(newLogo, newWide, newFavicon);
            // A browser empties its file boxes when the page comes back.
            foreach ((string? path, string field) in new[] { (newLogo, "Input.LogoFile"), (newWide, "Input.WideLogoFile"), (newFavicon, "Input.FaviconFile") })
            {
                if (path is not null)
                {
                    ModelState.AddModelError(field, "Choose this picture again.");
                }
            }

            return await ShowAgainAsync();
        }

        SiteTheme theme = await GetOrCreateThemeAsync();
        Apply(theme, Input.ToPalette());
        string?[] before = PicturesOf(theme);
        theme.LogoImagePath = newLogo ?? (Input.RemoveLogo ? null : theme.LogoImagePath);
        theme.WideLogoImagePath = newWide ?? (Input.RemoveWideLogo ? null : theme.WideLogoImagePath);
        theme.FaviconImagePath = newFavicon ?? (Input.RemoveFavicon ? null : theme.FaviconImagePath);
        await db.SaveChangesAsync();
        await DeleteAllAsync([.. before.Except(PicturesOf(theme))]);

        StopTryingOut();
        TempData.Success("Your colors and logos are live on the site.");
        return RedirectToPage();
    }

    /// <summary>Puts one of the listed palettes on the site, from its card or from the bar on the storefront.</summary>
    public async Task<IActionResult> OnPostUseAsync(string? key)
    {
        if (await themeReader.FindPaletteAsync(key) is not { } palette)
        {
            TempData.Error("That palette no longer exists.");
            return RedirectToPage();
        }

        Apply(await GetOrCreateThemeAsync(), palette);
        await db.SaveChangesAsync();
        StopTryingOut();
        TempData.Success($"\u201c{palette.Name}\u201d is live on the site.");
        return RedirectToPage();
    }

    /// <summary>Keeps the three colors under a name, without changing the site. The same name again replaces it.</summary>
    public async Task<IActionResult> OnPostSavePaletteAsync()
    {
        ValidateColors();
        string name = (Input.PaletteName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            ModelState.AddModelError("Input.PaletteName", "Enter a name for these colors.");
        }
        else if (SitePalette.BuiltIn.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            ModelState.AddModelError("Input.PaletteName", $"\u201c{name}\u201d is a built-in palette. Choose a different name.");
        }

        if (!ModelState.IsValid)
        {
            return await ShowAgainAsync();
        }

        SavedThemePalette? saved = (await db.SavedThemePalettes.ToListAsync())
            .FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (saved is null)
        {
            saved = new SavedThemePalette { CreatedAt = clock.GetUtcNow() };
            db.SavedThemePalettes.Add(saved);
        }

        SitePalette colors = Input.ToPalette();
        saved.Name = name;
        saved.PrimaryColor = colors.Primary;
        saved.SurfaceColor = colors.Surface;
        saved.AccentColor = colors.Accent;
        await db.SaveChangesAsync();
        TempData.Success($"Saved \u201c{name}\u201d to your palettes. The site hasn't changed yet." +
                         (Request.Form.Files.Any(f => f.Length > 0) ? " The new logo wasn't saved, so please choose it again." : string.Empty));
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeletePaletteAsync(int id)
    {
        if (await db.SavedThemePalettes.FindAsync(id) is { } palette)
        {
            db.SavedThemePalettes.Remove(palette);
            await db.SaveChangesAsync();
            TempData.Success($"Deleted \u201c{palette.Name}\u201d.");
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSeasonsAsync(bool enabled, List<string> seasonKeys)
    {
        await seasonalTheme.SaveSwitchesAsync(enabled, seasonKeys);
        TempData.Success("Seasonal theme saved.");
        return RedirectToPage(null, null, null, "seasons");
    }

    public async Task<IActionResult> OnPostResetAsync()
    {
        if (await db.SiteThemes.FindAsync(SiteTheme.SettingsId) is { } theme)
        {
            db.SiteThemes.Remove(theme);
            await db.SaveChangesAsync();
            await DeleteAllAsync(PicturesOf(theme));
        }

        StopTryingOut();
        TempData.Success("The original colors and logos are back.");
        return RedirectToPage();
    }

    private void StopTryingOut() => Response.Cookies.Delete(SiteThemeReader.PreviewCookie);

    private async Task<IActionResult> ShowAgainAsync()
    {
        await LoadStateAsync();
        return Page();
    }

    private async Task LoadStateAsync()
    {
        CurrentTheme = await themeReader.GetSavedAsync();
        Palettes = await themeReader.GetPalettesAsync();
        DateOnly today = Today;
        SeasonPromos = (await db.PromoCodes.AsNoTracking().Where(p => p.SeasonKey != null && p.ExpiresOn >= today).ToListAsync())
            .OrderByDescending(p => p.IsActive).DistinctBy(p => p.SeasonKey).ToDictionary(p => p.SeasonKey!);
        (SeasonalThemeEnabled, DisabledSeasonKeys) = await seasonalTheme.GetSwitchesAsync();
    }

    private async Task<SiteTheme> GetOrCreateThemeAsync()
    {
        SiteTheme? theme = await db.SiteThemes.FindAsync(SiteTheme.SettingsId);
        if (theme is null)
        {
            theme = new SiteTheme();
            db.SiteThemes.Add(theme);
        }

        return theme;
    }

    private static void Apply(SiteTheme theme, SitePalette palette)
    {
        theme.PrimaryColor = palette.Primary;
        theme.SurfaceColor = palette.Surface;
        theme.AccentColor = palette.Accent;
    }

    // Colors are written into a style block, so anything that isn't a plain color must stop here.
    private void ValidateColors()
    {
        (string Field, string Value)[] colors =
        [
            (nameof(Input.PrimaryColor), Input.PrimaryColor),
            (nameof(Input.SurfaceColor), Input.SurfaceColor),
            (nameof(Input.AccentColor), Input.AccentColor)
        ];
        bool allValid = true;
        foreach ((string field, string value) in colors)
        {
            if (!SitePalette.IsHex(value))
            {
                ModelState.AddModelError("Input." + field, "Enter a color like #1B2F4B.");
                allValid = false;
            }
        }

        if (allValid && !SitePalette.IsReadable(Input.PrimaryColor, Input.SurfaceColor))
        {
            ModelState.AddModelError(
                "Input.PrimaryColor", "The text and background colors are too close to read. Make one darker or the other lighter.");
        }
    }

    private async Task<string?> TryUploadAsync(IFormFile? file, string fieldKey)
    {
        if (file is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            await using Stream stream = file.OpenReadStream();
            return await images.SaveAsync(stream, file.Length, HttpContext.RequestAborted);
        }
        catch (InvalidDataException ex)
        {
            ModelState.AddModelError(fieldKey, ex.Message);
            return null;
        }
    }

    private static string?[] PicturesOf(SiteTheme theme) =>
        [theme.LogoImagePath, theme.WideLogoImagePath, theme.FaviconImagePath];

    private async Task DeleteAllAsync(params string?[] pictures)
    {
        foreach (string? picture in pictures)
        {
            await images.DeleteAsync(picture);
        }
    }
}
