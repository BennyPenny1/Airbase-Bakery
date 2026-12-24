using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account.Manage;

/// <summary>Turns two-step sign-in (an authenticator app code after the password) on and off.</summary>
public class TwoStepModel(
    UserManager<IdentityUser> userManager,
    SignInManager<IdentityUser> signInManager,
    ILogger<TwoStepModel> logger) : PageModel
{
    private const string Issuer = "Airbase Bakery";
    private const int BackupCodeCount = 10;

    public bool IsOn { get; private set; }
    public int BackupCodesLeft { get; private set; }
    public string SetupKey { get; private set; } = string.Empty;
    public string? QrSvg { get; private set; }
    public IReadOnlyList<string> NewBackupCodes { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync() =>
        await userManager.GetUserAsync(User) is { } user ? await ShowAsync(user) : NotFound();

    public async Task<IActionResult> OnPostTurnOnAsync([StringLength(12)] string? code)
    {
        if (await userManager.GetUserAsync(User) is not { } user)
        {
            return NotFound();
        }

        string digits = LoginWith2faModel.Clean(code);
        if (await userManager.GetTwoFactorEnabledAsync(user))
        {
            return RedirectToPage();
        }

        if (!ModelState.IsValid ||
            digits.Length == 0 ||
            !await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, digits))
        {
            ModelState.AddModelError(string.Empty, "That code didn't match. Check the app and try the newest code.");
            return await ShowAsync(user);
        }

        await userManager.SetTwoFactorEnabledAsync(user, true);
        await signInManager.RefreshSignInAsync(user);
        logger.LogInformation("Two-step sign-in turned on");
        return await ShowWithNewCodesAsync(user);
    }

    public async Task<IActionResult> OnPostNewCodesAsync(string? password)
    {
        if (await userManager.GetUserAsync(User) is not { } user)
        {
            return NotFound();
        }

        if (!await userManager.GetTwoFactorEnabledAsync(user))
        {
            return RedirectToPage();
        }

        return await ConfirmPasswordAsync(user, password) ? await ShowWithNewCodesAsync(user) : await ShowAsync(user);
    }

    public async Task<IActionResult> OnPostTurnOffAsync(string? password)
    {
        if (await userManager.GetUserAsync(User) is not { } user)
        {
            return NotFound();
        }

        if (!await ConfirmPasswordAsync(user, password))
        {
            return await ShowAsync(user);
        }

        await userManager.SetTwoFactorEnabledAsync(user, false);
        await userManager.ResetAuthenticatorKeyAsync(user);
        await signInManager.RefreshSignInAsync(user);
        logger.LogInformation("Two-step sign-in turned off");
        return RedirectToPage();
    }

    /// <summary>Wrong passwords count toward the account's normal lockout, so this can't be used to guess one.</summary>
    private async Task<bool> ConfirmPasswordAsync(IdentityUser user, string? password)
    {
        Microsoft.AspNetCore.Identity.SignInResult result =
            await signInManager.CheckPasswordSignInAsync(user, password ?? string.Empty, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            return true;
        }

        ModelState.AddModelError(string.Empty, result.IsLockedOut
            ? "Too many wrong passwords. Try again in 15 minutes."
            : "That password isn't right.");
        return false;
    }

    private async Task<IActionResult> ShowWithNewCodesAsync(IdentityUser user)
    {
        NewBackupCodes = [.. await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, BackupCodeCount) ?? []];
        return await ShowAsync(user);
    }

    private async Task<IActionResult> ShowAsync(IdentityUser user)
    {
        IsOn = await userManager.GetTwoFactorEnabledAsync(user);
        if (IsOn)
        {
            BackupCodesLeft = await userManager.CountRecoveryCodesAsync(user);
            return Page();
        }

        string? key = await userManager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await userManager.ResetAuthenticatorKeyAsync(user);
            await signInManager.RefreshSignInAsync(user);
            key = await userManager.GetAuthenticatorKeyAsync(user);
        }

        SetupKey = string.Join(' ', key!.Chunk(4).Select(part => new string(part)));
        string issuer = Uri.EscapeDataString(Issuer);
        string link = $"otpauth://totp/{issuer}:{Uri.EscapeDataString(user.Email!)}?secret={key}&issuer={issuer}";
        try
        {
            QrSvg = QrCodeSvg.Render(link, quietZone: 2, ariaLabel: "QR code for your authenticator app");
        }
        catch (ArgumentException)
        {
            // A very long email address doesn't fit in the code; the key can still be typed in.
        }

        return Page();
    }
}
