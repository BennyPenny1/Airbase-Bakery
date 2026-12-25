using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account;

/// <summary>Second sign-in step: a code from the authenticator app, or one of the saved backup codes.</summary>
[AllowAnonymous]
public class LoginWith2faModel(SignInManager<IdentityUser> signInManager, ILogger<LoginWith2faModel> logger) : PageModel
{
    [BindProperty]
    [Required(ErrorMessage = "Enter a code.")]
    [StringLength(24)]
    public string Code { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)]
    public bool RememberMe { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public async Task<IActionResult> OnGetAsync() =>
        await signInManager.GetTwoFactorAuthenticationUserAsync() is null ? RedirectToPage("./Login", new { ReturnUrl }) : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (await signInManager.GetTwoFactorAuthenticationUserAsync() is not { } user)
        {
            return RedirectToPage("./Login", new { ReturnUrl });
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        string digits = Clean(Code);
        bool isAppCode = digits.Length == 6 && digits.All(char.IsAsciiDigit);
        Microsoft.AspNetCore.Identity.SignInResult result;
        if (isAppCode)
        {
            result = await signInManager.TwoFactorAuthenticatorSignInAsync(digits, RememberMe, rememberClient: false);
        }
        else
        {
            result = await signInManager.TwoFactorRecoveryCodeSignInAsync(Code.Replace(" ", string.Empty).Trim());
            if (result is { Succeeded: false, IsLockedOut: false })
            {
                // Identity doesn't count wrong backup codes by itself.
                await signInManager.UserManager.AccessFailedAsync(user);
            }
        }

        if (result.Succeeded)
        {
            logger.LogInformation("User signed in with a second step");
            return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : "~/");
        }

        if (result.IsLockedOut || await signInManager.UserManager.IsLockedOutAsync(user))
        {
            return RedirectToPage("./Lockout", new { ReturnUrl });
        }

        ModelState.AddModelError(string.Empty, "That code didn't work. Try the newest code in the app.");
        return Page();
    }

    internal static string Clean(string? code) =>
        (code ?? string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty).Trim();
}
