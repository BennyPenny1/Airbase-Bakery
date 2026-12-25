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

    /// <summary>Carried through the emailed link, so they can still get back to their cart.</summary>
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public class InputModel
    {
        [Required(ErrorMessage = "Enter your email.")]
        [EmailAddress(ErrorMessage = "That doesn't look like an email address.")]
        public string Email { get; set; } = string.Empty;
    }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        string? returnUrl = Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : null;
        IdentityUser? user = await userManager.FindByEmailAsync(Input.Email.Trim());
        if (user is not null)
        {
            string code = await userManager.GeneratePasswordResetTokenAsync(user);
            string callbackUrl = Url.EmailedLink(
                "/Account/ResetPassword",
                new { area = "Identity", code = EmailedLinks.Encode(code), email = user.Email, returnUrl },
                siteOptions.Value);

            await emailSender.SendEmailAsync(
                user.Email!, // never what was typed: the database can match an address that only looks the same
                CustomerEmails.PasswordResetSubject,
                CustomerEmails.PasswordResetBody(callbackUrl));
        }

        // Always redirect to confirmation to prevent account enumeration.
        return RedirectToPage("./ForgotPasswordConfirmation", new { returnUrl });
    }
}
