using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account;

/// <summary>
/// Opened from the email sent to a new account's address. It asks for a press of a button, because mail programs open
/// links to check them, and that must not confirm an account someone else made with this address.
/// </summary>
[AllowAnonymous]
public class ConfirmEmailModel(UserManager<IdentityUser> userManager, AccountData accountData) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? UserId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Code { get; set; }

    public bool LinkWorks { get; private set; } = true;
    public bool Done { get; private set; }

    public void OnGet() => LinkWorks = !string.IsNullOrEmpty(UserId) && EmailedLinks.Decode(Code) is { Length: > 0 };

    public async Task OnPostAsync() =>
        LinkWorks = Done = !string.IsNullOrEmpty(UserId) && EmailedLinks.Decode(Code) is { Length: > 0 } token &&
                           await userManager.FindByIdAsync(UserId) is { } user &&
                           (await accountData.ConfirmEmailAsync(user, token)).Succeeded;
}
