using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account;

[AllowAnonymous]
public class ResetPasswordModel(UserManager<IdentityUser> userManager, AccountData accountData) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public class InputModel
    {
        [Required(ErrorMessage = "Enter your email.")]
        [EmailAddress(ErrorMessage = "That doesn't look like an email address.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Choose a new password.")]
        [StringLength(100, ErrorMessage = "Use {2} to {1} characters.", MinimumLength = 10)]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [Compare("Password", ErrorMessage = "The two passwords don't match.")]
        public string ConfirmPassword { get; set; } = string.Empty;

        [Required]
        public string Code { get; set; } = string.Empty;
    }

    public IActionResult OnGet(string? code = null, string? email = null)
    {
        if (EmailedLinks.Decode(code) is not { Length: > 0 } token)
        {
            TempData.Error("That link didn't work. Enter your email to get a new one.");
            return RedirectToPage("./ForgotPassword", new { ReturnUrl });
        }

        Input = new InputModel
        {
            Code = token,
            Email = email ?? string.Empty
        };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        IdentityUser? user = await userManager.FindByEmailAsync(Input.Email.Trim());
        // An unknown email gets the same answer as a bad link, so this page doesn't tell who has an account.
        IdentityResult result = user is null
            ? IdentityResult.Failed(userManager.ErrorDescriber.InvalidToken())
            : await userManager.ResetPasswordAsync(user, Input.Code, Input.Password);
        if (user is not null && result.Succeeded)
        {
            // The locked-out page sends people here, so a new password lets them back in.
            await userManager.SetLockoutEndDateAsync(user, null);
            await userManager.ResetAccessFailedCountAsync(user);
            await accountData.EmailProvenAsync(user); // the link only went to their address
            return RedirectToPage("./ResetPasswordConfirmation", new { ReturnUrl });
        }

        ModelState.AddIdentityErrors(result, "Input.Password");
        return Page();
    }
}
