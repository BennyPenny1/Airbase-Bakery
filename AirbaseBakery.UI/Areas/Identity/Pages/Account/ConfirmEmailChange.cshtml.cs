using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account;

/// <summary>Opened from the email sent to a new address. A button makes the change, because mail programs open links to check them.</summary>
[AllowAnonymous]
public class ConfirmEmailChangeModel(
    UserManager<IdentityUser> userManager,
    SignInManager<IdentityUser> signInManager,
    AccountData accountData) : PageModel
{
    public bool LinkWorks { get; private set; }
    public string? NewEmail { get; private set; }

    public void OnGet(string? userId, string? email, string? code) =>
        (LinkWorks, NewEmail) = (userId is not null && email is not null && EmailedLinks.Decode(code) is not null, email);

    public async Task<IActionResult> OnPostAsync(string? userId, string? email, string? code)
    {
        // A second click finds it done already.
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
