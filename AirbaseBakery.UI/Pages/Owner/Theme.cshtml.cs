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
    public sealed record PaletteView(
        int? Id,
        string Key,
        string Name,
        bool IsBuiltIn,
        string Primary,
        string Surface,
        string Secondary);

    public static readonly PaletteView DefaultPalette = new(
        null,
        "airbase-default",
        "Airbase Default",
        true,
        SiteThemeReader.DefaultPrimary,
        SiteThemeReader.DefaultSurface,
        SiteThemeReader.DefaultSecondary);

    [BindProperty]
    public ThemeInput Input { get; set; } = new();

    public ResolvedTheme CurrentTheme { get; private set; } = null!;
    public List<PaletteView> Palettes { get; private set; } = [];
    public int? ActivePaletteId { get; private set; }
    public string PhotoSizeLimit => images.SizeLimit;
    public DateOnly Today => calendar.Today;
    public bool SeasonalThemeEnabled { get; private set; }
    public IReadOnlyList<string> DisabledSeasonKeys { get; private set; } = [];

    public class ThemeInput
    {
        public int? EditingPaletteId { get; set; }

        [StringLength(80)]
        public string? PaletteName { get; set; }

        [Required] public string PrimaryColor { get; set; } = DefaultPalette.Primary;
        [Required] public string SurfaceColor { get; set; } = DefaultPalette.Surface;
        [Required] public string SecondaryColor { get; set; } = DefaultPalette.Secondary;
        public string? PresetName { get; set; }

        public IFormFile? LogoFile { get; set; }
        public bool RemoveLogo { get; set; }

        public IFormFile? FaviconFile { get; set; }
        public bool RemoveFavicon { get; set; }
    }

    public async Task OnGetAsync()
    {
        await LoadStateAsync();
        Input = new ThemeInput
        {
            EditingPaletteId = ActivePaletteId,
            PaletteName = ActivePaletteId is { } id
                ? Palettes.FirstOrDefault(p => p.Id == id)?.Name
                : null,
            PrimaryColor = CurrentTheme.Primary,
            SurfaceColor = CurrentTheme.Surface,
            SecondaryColor = CurrentTheme.Secondary,
            PresetName = CurrentTheme.PresetName ?? DefaultPalette.Key
        };
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        ValidateAllColors();
        string? newLogo = await TryUploadAsync(Input.LogoFile, "Input.LogoFile");
        string? newFavicon = await TryUploadAsync(Input.FaviconFile, "Input.FaviconFile");

        if (!ModelState.IsValid)
        {
            await DeleteIfPresentAsync(newLogo);
            await DeleteIfPresentAsync(newFavicon);
            await LoadStateAsync();
            return Page();
        }

        SiteTheme entity = await GetOrCreateThemeEntityAsync();
        ApplyColorsToEntity(entity, Input);
        entity.ActivePaletteId = Input.EditingPaletteId;
        entity.PresetName = Input.EditingPaletteId is { } pid
            ? $"palette-{pid}"
            : (string.IsNullOrWhiteSpace(Input.PresetName) ? DefaultPalette.Key : Input.PresetName.Trim());

        var oldFilesToDelete = new List<string>();
        if (newLogo is not null)
        {
            if (entity.LogoImagePath is not null) oldFilesToDelete.Add(entity.LogoImagePath);
            entity.LogoImagePath = newLogo;
        }
        else if (Input.RemoveLogo && entity.LogoImagePath is not null)
        {
            oldFilesToDelete.Add(entity.LogoImagePath);
            entity.LogoImagePath = null;
        }

        if (newFavicon is not null)
        {
            if (entity.FaviconImagePath is not null) oldFilesToDelete.Add(entity.FaviconImagePath);
            entity.FaviconImagePath = newFavicon;
        }
        else if (Input.RemoveFavicon && entity.FaviconImagePath is not null)
        {
            oldFilesToDelete.Add(entity.FaviconImagePath);
            entity.FaviconImagePath = null;
        }

        if (Input.EditingPaletteId is { } editId)
        {
            SavedThemePalette? saved = await db.SavedThemePalettes.FirstOrDefaultAsync(p => p.Id == editId);
            if (saved is not null)
            {
                if (!string.IsNullOrWhiteSpace(Input.PaletteName))
                {
                    saved.Name = Input.PaletteName.Trim();
                }

                CopyColorsToPalette(saved, Input);
            }
        }

        await db.SaveChangesAsync();
        foreach (string oldPath in oldFilesToDelete)
        {
            await images.DeleteAsync(oldPath);
        }

        TempData.Success("Theme colors and logos updated across your storefront.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSavePaletteAsync()
    {
        ValidateAllColors();
        string name = (Input.PaletteName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ModelState.AddModelError("Input.PaletteName", "Enter a name for your saved palette.");
        }
        else if (string.Equals(name, DefaultPalette.Name, StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError("Input.PaletteName", "Airbase Default is the built-in default palette. Choose a different name.");
        }

        if (!ModelState.IsValid)
        {
            await LoadStateAsync();
            return Page();
        }

        SavedThemePalette? palette = null;
        if (Input.EditingPaletteId is { } editId)
        {
            palette = await db.SavedThemePalettes.FirstOrDefaultAsync(p => p.Id == editId);
        }

        bool isNew = palette is null;
        if (palette is null)
        {
            palette = new SavedThemePalette
            {
                CreatedAt = clock.GetUtcNow()
            };
            db.SavedThemePalettes.Add(palette);
        }

        palette.Name = name;
        CopyColorsToPalette(palette, Input);
        await db.SaveChangesAsync();

        SiteTheme entity = await GetOrCreateThemeEntityAsync();
        ApplyColorsToEntity(entity, Input);
        entity.ActivePaletteId = palette.Id;
        entity.PresetName = $"palette-{palette.Id}";
        await db.SaveChangesAsync();

        TempData.Success(isNew
            ? $"Saved new palette \"{palette.Name}\" and applied it to your storefront."
            : $"Updated palette \"{palette.Name}\" and applied it to your storefront.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeletePaletteAsync(int id)
    {
        SavedThemePalette? palette = await db.SavedThemePalettes.FirstOrDefaultAsync(p => p.Id == id);
        if (palette is not null)
        {
            SiteTheme? theme = await db.SiteThemes.FirstOrDefaultAsync(t => t.Id == SiteTheme.SettingsId);
            if (theme?.ActivePaletteId == id)
            {
                theme.ActivePaletteId = null;
                theme.PresetName = DefaultPalette.Key;
            }

            db.SavedThemePalettes.Remove(palette);
            await db.SaveChangesAsync();
            TempData.Success($"Deleted saved palette \"{palette.Name}\".");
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
        SiteTheme? entity = await db.SiteThemes.FirstOrDefaultAsync(t => t.Id == SiteTheme.SettingsId);
        if (entity is not null)
        {
            string?[] oldPaths = [entity.LogoImagePath, entity.FaviconImagePath, entity.HeroImagePath];
            db.SiteThemes.Remove(entity);
            await db.SaveChangesAsync();
            foreach (string? p in oldPaths)
            {
                await DeleteIfPresentAsync(p);
            }
        }

        TempData.Success("Restored the Airbase Default colors (#1E324A, #F5F3EE, #B87D3B) and logos.");
        return RedirectToPage();
    }

    private async Task LoadStateAsync()
    {
        CurrentTheme = await themeReader.GetAsync();
        (SeasonalThemeEnabled, DisabledSeasonKeys) = await seasonalTheme.GetSwitchesAsync();
        SiteTheme? entity = await db.SiteThemes.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == SiteTheme.SettingsId);
        ActivePaletteId = entity?.ActivePaletteId;

        List<SavedThemePalette> saved = await db.SavedThemePalettes.AsNoTracking()
            .OrderBy(p => p.Id)
            .ToListAsync();

        Palettes = [DefaultPalette];
        Palettes.AddRange(saved.Select(p => new PaletteView(
            p.Id,
            $"palette-{p.Id}",
            p.Name,
            false,
            p.PrimaryColor,
            p.BackgroundColor,
            p.AccentColor)));
    }

    private async Task<SiteTheme> GetOrCreateThemeEntityAsync()
    {
        SiteTheme? entity = await db.SiteThemes.FirstOrDefaultAsync(t => t.Id == SiteTheme.SettingsId);
        if (entity is null)
        {
            entity = new SiteTheme { Id = SiteTheme.SettingsId };
            db.SiteThemes.Add(entity);
        }

        return entity;
    }

    private void ValidateAllColors()
    {
        ValidateColor(nameof(Input.PrimaryColor), Input.PrimaryColor);
        ValidateColor(nameof(Input.SurfaceColor), Input.SurfaceColor);
        ValidateColor(nameof(Input.SecondaryColor), Input.SecondaryColor);
    }

    private static void ApplyColorsToEntity(SiteTheme entity, ThemeInput input)
    {
        string primary = Normalize(input.PrimaryColor);
        string surface = Normalize(input.SurfaceColor);
        string secondary = Normalize(input.SecondaryColor);

        // 3 Core Little Drum tokens
        entity.PrimaryColor = primary;
        entity.BackgroundColor = surface;
        entity.AccentColor = secondary;

        // Keep legacy schema columns synchronized cleanly
        entity.PrimaryDarkColor = primary;
        entity.TextColor = primary;
        entity.BorderColor = primary;
        entity.TertiaryColor = primary;
        entity.MidnightColor = primary;
        entity.SurfaceColor = surface;
        entity.SandColor = surface;
        entity.AccentTextColor = secondary;
        entity.HighlightColor = secondary;
        entity.WarningColor = secondary;
    }

    private static void CopyColorsToPalette(SavedThemePalette palette, ThemeInput input)
    {
        string primary = Normalize(input.PrimaryColor);
        string surface = Normalize(input.SurfaceColor);
        string secondary = Normalize(input.SecondaryColor);

        palette.PrimaryColor = primary;
        palette.BackgroundColor = surface;
        palette.AccentColor = secondary;

        palette.PrimaryDarkColor = primary;
        palette.TextColor = primary;
        palette.BorderColor = primary;
        palette.TertiaryColor = primary;
        palette.MidnightColor = primary;
        palette.SurfaceColor = surface;
        palette.SandColor = surface;
        palette.AccentTextColor = secondary;
        palette.HighlightColor = secondary;
        palette.WarningColor = secondary;
    }

    private void ValidateColor(string fieldName, string? value)
    {
        if (!SiteThemeReader.IsValidHex(value))
        {
            ModelState.AddModelError("Input." + fieldName, "Enter a valid hex color like #1E324A.");
        }
    }

    private static string Normalize(string hex) => hex.Trim().ToLowerInvariant();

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

    private async Task DeleteIfPresentAsync(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            await images.DeleteAsync(path);
        }
    }
}
