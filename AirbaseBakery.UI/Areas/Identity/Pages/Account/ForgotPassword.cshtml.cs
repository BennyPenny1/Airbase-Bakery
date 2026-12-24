using System.ComponentModel.DataAnnotations;
using System.Text;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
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
            code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));
            string callbackUrl = Url.Page(
                "/Account/ResetPassword",
                pageHandler: null,
                values: new { area = "Identity", code, email = user.Email },
                protocol: Request.Scheme) ?? string.Empty;

            // Use the configured site address when there is one: the Host header comes from the visitor, and a forged
            // one would put someone else's domain in the reset link.
            string? origin = siteOptions.Value.PublicOrigin;
            if (!string.IsNullOrWhiteSpace(origin) && Uri.TryCreate(callbackUrl, UriKind.Absolute, out Uri? link))
            {
                callbackUrl = origin.TrimEnd('/') + link.PathAndQuery;
            }

            await emailSender.SendEmailAsync(
                Input.Email.Trim(),
                CustomerEmails.PasswordResetSubject,
                CustomerEmails.PasswordResetBody(callbackUrl));
        }

        // Always redirect to confirmation to prevent account enumeration.
        return RedirectToPage("./ForgotPasswordConfirmation");
    }
}
