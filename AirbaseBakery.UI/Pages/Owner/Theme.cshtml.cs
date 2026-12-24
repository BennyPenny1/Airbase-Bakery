using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class ThemeModel(
    StoreDbContext db,
    SiteThemeReader themeReader,
    ImageUploads images,
    TimeProvider clock) : PageModel
{
    public sealed record PaletteView(
        int? Id,
        string Key,
        string Name,
        bool IsBuiltIn,
        string Primary,
        string Secondary,
        string Tertiary,
        string Neutral,
        string AccentSunflower,
        string AccentButter,
        string AccentOrange,
        string AccentFuchsia,
        string AccentIce,
        string AccentCyan,
        string AccentBlush,
        string AccentLavender,
        string Wine,
        string Midnight);

    public static readonly PaletteView DefaultPalette = new(
        null, "okapi-default", "Okapi Default", true,
        SiteThemeReader.DefaultPrimary,
        SiteThemeReader.DefaultSecondary,
        SiteThemeReader.DefaultTertiary,
        SiteThemeReader.DefaultNeutral,
        SiteThemeReader.DefaultAccentSunflower,
        SiteThemeReader.DefaultAccentButter,
        SiteThemeReader.DefaultAccentOrange,
        SiteThemeReader.DefaultAccentFuchsia,
        SiteThemeReader.DefaultAccentIce,
        SiteThemeReader.DefaultAccentCyan,
        SiteThemeReader.DefaultAccentBlush,
        SiteThemeReader.DefaultAccentLavender,
        SiteThemeReader.DefaultWine,
        SiteThemeReader.DefaultMidnight);

    [BindProperty]
    public ThemeInput Input { get; set; } = new();

    public ResolvedTheme CurrentTheme { get; private set; } = null!;
    public List<PaletteView> Palettes { get; private set; } = [];
    public int? ActivePaletteId { get; private set; }
    public string PhotoSizeLimit => images.SizeLimit;

    public class ThemeInput
    {
        public int? EditingPaletteId { get; set; }

        [StringLength(80)]
        public string? PaletteName { get; set; }

        [Required] public string PrimaryColor { get; set; } = DefaultPalette.Primary;
        [Required] public string SecondaryColor { get; set; } = DefaultPalette.Secondary;
        [Required] public string TertiaryColor { get; set; } = DefaultPalette.Tertiary;
        [Required] public string NeutralColor { get; set; } = DefaultPalette.Neutral;
        [Required] public string AccentSunflowerColor { get; set; } = DefaultPalette.AccentSunflower;
        [Required] public string AccentButterColor { get; set; } = DefaultPalette.AccentButter;
        [Required] public string AccentOrangeColor { get; set; } = DefaultPalette.AccentOrange;
        [Required] public string AccentFuchsiaColor { get; set; } = DefaultPalette.AccentFuchsia;
        [Required] public string AccentIceColor { get; set; } = DefaultPalette.AccentIce;
        [Required] public string AccentCyanColor { get; set; } = DefaultPalette.AccentCyan;
        [Required] public string AccentBlushColor { get; set; } = DefaultPalette.AccentBlush;
        [Required] public string AccentLavenderColor { get; set; } = DefaultPalette.AccentLavender;
        [Required] public string WineColor { get; set; } = DefaultPalette.Wine;
        [Required] public string MidnightColor { get; set; } = DefaultPalette.Midnight;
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
            SecondaryColor = CurrentTheme.Secondary,
            TertiaryColor = CurrentTheme.Tertiary,
            NeutralColor = CurrentTheme.Neutral,
            AccentSunflowerColor = CurrentTheme.AccentSunflower,
            AccentButterColor = CurrentTheme.AccentButter,
            AccentOrangeColor = CurrentTheme.AccentOrange,
            AccentFuchsiaColor = CurrentTheme.AccentFuchsia,
            AccentIceColor = CurrentTheme.AccentIce,
            AccentCyanColor = CurrentTheme.AccentCyan,
            AccentBlushColor = CurrentTheme.AccentBlush,
            AccentLavenderColor = CurrentTheme.AccentLavender,
            WineColor = CurrentTheme.Wine,
            MidnightColor = CurrentTheme.Midnight,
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
            ModelState.AddModelError("Input.PaletteName", "Okapi Default is the built-in default palette. Choose a different name.");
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

        TempData.Success("Restored the Okapi Default theme colors and logos.");
        return RedirectToPage();
    }

    private async Task LoadStateAsync()
    {
        CurrentTheme = await themeReader.GetAsync();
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
            p.TextColor,
            p.TertiaryColor,
            p.BackgroundColor,
            p.AccentSunflowerColor,
            p.AccentButterColor,
            p.AccentOrangeColor,
            p.AccentFuchsiaColor,
            p.AccentIceColor,
            p.AccentCyanColor,
            p.AccentBlushColor,
            p.AccentLavenderColor,
            p.WineColor,
            p.MidnightColor)));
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
        ValidateColor(nameof(Input.SecondaryColor), Input.SecondaryColor);
        ValidateColor(nameof(Input.TertiaryColor), Input.TertiaryColor);
        ValidateColor(nameof(Input.NeutralColor), Input.NeutralColor);
        ValidateColor(nameof(Input.AccentSunflowerColor), Input.AccentSunflowerColor);
        ValidateColor(nameof(Input.AccentButterColor), Input.AccentButterColor);
        ValidateColor(nameof(Input.AccentOrangeColor), Input.AccentOrangeColor);
        ValidateColor(nameof(Input.AccentFuchsiaColor), Input.AccentFuchsiaColor);
        ValidateColor(nameof(Input.AccentIceColor), Input.AccentIceColor);
        ValidateColor(nameof(Input.AccentCyanColor), Input.AccentCyanColor);
        ValidateColor(nameof(Input.AccentBlushColor), Input.AccentBlushColor);
        ValidateColor(nameof(Input.AccentLavenderColor), Input.AccentLavenderColor);
        ValidateColor(nameof(Input.WineColor), Input.WineColor);
        ValidateColor(nameof(Input.MidnightColor), Input.MidnightColor);
    }

    private static void ApplyColorsToEntity(SiteTheme entity, ThemeInput input)
    {
        string primary = Normalize(input.PrimaryColor);
        string secondary = Normalize(input.SecondaryColor);
        string tertiary = Normalize(input.TertiaryColor);
        string neutral = Normalize(input.NeutralColor);
        string sunflower = Normalize(input.AccentSunflowerColor);
        string butter = Normalize(input.AccentButterColor);
        string orange = Normalize(input.AccentOrangeColor);
        string fuchsia = Normalize(input.AccentFuchsiaColor);
        string ice = Normalize(input.AccentIceColor);
        string cyan = Normalize(input.AccentCyanColor);
        string blush = Normalize(input.AccentBlushColor);
        string lavender = Normalize(input.AccentLavenderColor);
        string wine = Normalize(input.WineColor);
        string midnight = Normalize(input.MidnightColor);

        // 14 Okapi Bakehouse color tokens
        entity.PrimaryColor = primary;
        entity.TextColor = secondary;
        entity.TertiaryColor = tertiary;
        entity.BackgroundColor = neutral;
        entity.AccentSunflowerColor = sunflower;
        entity.AccentButterColor = butter;
        entity.AccentOrangeColor = orange;
        entity.AccentFuchsiaColor = fuchsia;
        entity.AccentIceColor = ice;
        entity.AccentCyanColor = cyan;
        entity.AccentBlushColor = blush;
        entity.AccentLavenderColor = lavender;
        entity.WineColor = wine;
        entity.MidnightColor = midnight;

        // Keep legacy columns synchronized for schema compatibility
        entity.PrimaryDarkColor = tertiary;
        entity.AccentColor = fuchsia;
        entity.AccentTextColor = wine;
        entity.HighlightColor = sunflower;
        entity.SandColor = butter;
        entity.SurfaceColor = neutral;
        entity.SuccessColor = cyan;
        entity.WarningColor = orange;
    }

    private static void CopyColorsToPalette(SavedThemePalette palette, ThemeInput input)
    {
        string primary = Normalize(input.PrimaryColor);
        string secondary = Normalize(input.SecondaryColor);
        string tertiary = Normalize(input.TertiaryColor);
        string neutral = Normalize(input.NeutralColor);
        string sunflower = Normalize(input.AccentSunflowerColor);
        string butter = Normalize(input.AccentButterColor);
        string orange = Normalize(input.AccentOrangeColor);
        string fuchsia = Normalize(input.AccentFuchsiaColor);
        string ice = Normalize(input.AccentIceColor);
        string cyan = Normalize(input.AccentCyanColor);
        string blush = Normalize(input.AccentBlushColor);
        string lavender = Normalize(input.AccentLavenderColor);
        string wine = Normalize(input.WineColor);
        string midnight = Normalize(input.MidnightColor);

        palette.PrimaryColor = primary;
        palette.TextColor = secondary;
        palette.TertiaryColor = tertiary;
        palette.BackgroundColor = neutral;
        palette.AccentSunflowerColor = sunflower;
        palette.AccentButterColor = butter;
        palette.AccentOrangeColor = orange;
        palette.AccentFuchsiaColor = fuchsia;
        palette.AccentIceColor = ice;
        palette.AccentCyanColor = cyan;
        palette.AccentBlushColor = blush;
        palette.AccentLavenderColor = lavender;
        palette.WineColor = wine;
        palette.MidnightColor = midnight;

        palette.PrimaryDarkColor = tertiary;
        palette.AccentColor = fuchsia;
        palette.AccentTextColor = wine;
        palette.HighlightColor = sunflower;
        palette.SandColor = butter;
        palette.SurfaceColor = neutral;
        palette.SuccessColor = cyan;
        palette.WarningColor = orange;
    }

    private void ValidateColor(string fieldName, string? value)
    {
        if (!SiteThemeReader.IsValidHex(value))
        {
            ModelState.AddModelError("Input." + fieldName, "Enter a valid hex color like #e0007a.");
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
