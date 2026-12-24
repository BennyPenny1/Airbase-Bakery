using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Encodings.Web;
using AirbaseBakery.Core.Options;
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
                "Reset your password",
                $"<p>Click the button below to reset your Airbase Bakery password:</p>" +
                $"<p style=\"margin:18px 0;\"><a href='{HtmlEncoder.Default.Encode(callbackUrl)}' style=\"display:inline-block;padding:12px 20px;background:#1E324A;color:#F5F3EE;text-decoration:none;font-weight:700;text-transform:uppercase;letter-spacing:0.06em;font-size:13px;\">Reset Password</a></p>" +
                $"<p style=\"font-size:13px;color:#4B5D73;\">Or paste this link into your browser:<br/>{HtmlEncoder.Default.Encode(callbackUrl)}</p>");
        }

        // Always redirect to confirmation to prevent account enumeration.
        return RedirectToPage("./ForgotPasswordConfirmation");
    }
}
