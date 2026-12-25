using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account;

[AllowAnonymous]
public class ForgotPasswordModel(UserManager<IdentityUser> userManager, IEmailSender emailSender, IOptions<StripeOptions> siteOptions) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public class InputModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;
    }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        IdentityUser? user = await userManager.FindByEmailAsync(Input.Email.Trim());
        if (user is not null)
        {
            string code = await userManager.GeneratePasswordResetTokenAsync(user);
            string callbackUrl = Url.EmailedAccountLink(
                "/Account/ResetPassword",
                new { area = "Identity", code = EmailedLinks.Encode(code), email = user.Email },
                siteOptions.Value);

            await emailSender.SendEmailAsync(
                Input.Email.Trim(),
                CustomerEmails.PasswordResetSubject,
                CustomerEmails.PasswordResetBody(callbackUrl));
        }

        // Always redirect to confirmation to prevent account enumeration.
        return RedirectToPage("./ForgotPasswordConfirmation");
    }
}
