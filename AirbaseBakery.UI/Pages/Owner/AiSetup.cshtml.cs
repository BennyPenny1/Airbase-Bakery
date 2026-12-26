using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>What the AI setup panel (_AiSetup) shows. The key itself is never part of it.</summary>
/// <param name="Model">Null when the service's usual model is used.</param>
/// <param name="SavedProvider">The service the saved key is for, or null without a working key.</param>
/// <param name="ReturnUrl">Where to go after saving; null is the page the panel is on.</param>
public sealed record AiSetupView(
    string Provider,
    string? Model,
    string? Address,
    string? SavedProvider,
    string? ReturnUrl = null,
    string? Error = null)
{
    public bool IsOn => SavedProvider is not null;
}

/// <summary>Where the owner chooses an AI service and gives the site a key for it.</summary>
public class AiSetupModel(AiHelper ai) : PageModel
{
    public AiSetupView Setup { get; private set; } = null!;

    /// <summary>The panel's current state, for any page that shows it.</summary>
    public static async Task<AiSetupView> LoadAsync(AiHelper ai, CancellationToken cancellationToken = default)
    {
        AiSettings settings = await ai.SettingsAsync(cancellationToken) ?? new AiSettings();
        AiProvider? provider = AiProviders.Find(settings.Provider);
        return new AiSetupView(
            settings.Provider,
            settings.Model == provider?.Model ? null : settings.Model.TrimToNull(),
            settings.Address,
            await ai.IsOnAsync(cancellationToken) ? settings.Provider : null);
    }

    public async Task OnGetAsync(string? returnUrl, CancellationToken cancellationToken) =>
        Setup = await LoadAsync(ai, cancellationToken) with { ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null };

    public async Task<IActionResult> OnPostAsync(
        string? provider, string? model, string? address, string? key, string? returnUrl,
        CancellationToken cancellationToken)
    {
        bool wasOn = await ai.IsOnAsync(cancellationToken);
        try
        {
            await ai.SaveAsync(provider ?? string.Empty, model, address, key, cancellationToken);
        }
        catch (AiException exception)
        {
            // Everything typed stays, except the key.
            Setup = await LoadAsync(ai, cancellationToken) with
            {
                Provider = provider ?? AiProviders.Claude,
                Model = model,
                Address = address,
                ReturnUrl = Url.IsLocalUrl(returnUrl) ? returnUrl : null,
                Error = exception.Message
            };
            ModelState.Clear();
            return Page();
        }

        TempData.Success(wasOn ? "AI helper saved." : "The AI helper is on.");
        return Back(returnUrl);
    }

    public async Task<IActionResult> OnPostTurnOffAsync(string? returnUrl, CancellationToken cancellationToken)
    {
        await ai.RemoveAsync(cancellationToken);
        TempData.Success("The AI helper is off and your key was deleted.");
        return Back(returnUrl);
    }

    private IActionResult Back(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage();
}
