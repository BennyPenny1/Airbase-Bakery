using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account;

/// <summary>Opened from the email sent to a new address. Shows its page only when the link doesn't work.</summary>
[AllowAnonymous]
public class ConfirmEmailChangeModel(
    UserManager<IdentityUser> userManager,
    SignInManager<IdentityUser> signInManager,
    AccountData accountData) : PageModel
{
    public async Task<IActionResult> OnGetAsync(string? userId, string? email, string? code)
    {
        // A second click, or a mail program that opened the link before they did, finds it done already.
        if (userId is null || email is null || EmailedLinks.Decode(code) is not { } token ||
            await userManager.FindByIdAsync(userId) is not { } user ||
            !string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase) &&
            !(await accountData.ChangeEmailAsync(user, email, token)).Succeeded)
        {
            return Page();
        }

        TempData.Success($"Done. You now sign in with {email}.");
        if (userManager.GetUserId(User) != user.Id)
        {
            return RedirectToPage("./Login");
        }

        await signInManager.RefreshSignInAsync(user);
        return RedirectToPage("./Manage/Email");
    }
}
