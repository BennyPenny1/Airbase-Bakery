using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account.Manage;

/// <summary>Starts an email change. It takes effect once the link sent to the new address is opened.</summary>
public class EmailModel(
    UserManager<IdentityUser> userManager,
    SignInManager<IdentityUser> signInManager,
    IEmailSender emailSender,
    IEmailDelivery delivery,
    EmailConfirmations confirmations,
    IOptions<StripeOptions> site) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? CurrentEmail { get; private set; }
    public bool CanSend => delivery is not UnconfiguredEmailDelivery;

    public class InputModel
    {
        [Required(ErrorMessage = "Type your new email.")]
        [FullEmail]
        [StringLength(254)]
        public string NewEmail { get; set; } = string.Empty;

        [Required(ErrorMessage = "Type your password.")]
        public string Password { get; set; } = string.Empty;
    }

    public async Task<IActionResult> OnGetAsync() =>
        await userManager.GetUserAsync(User) is { } user ? Show(user) : NotFound();

    public async Task<IActionResult> OnPostAsync()
    {
        if (await userManager.GetUserAsync(User) is not { } user)
        {
            return NotFound();
        }

        string email = Input.NewEmail?.Trim() ?? string.Empty;
        if (string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase))
        {
            ModelState.AddModelError("Input.NewEmail", "That's the email you already use.");
        }

        if (!CanSend || !ModelState.IsValid || !await signInManager.ConfirmPasswordAsync(user, Input.Password, ModelState))
        {
            return Show(user);
        }

        string code = await userManager.GenerateChangeEmailTokenAsync(user, email);
        string link = Url.EmailedLink(
            "/Account/ConfirmEmailChange",
            new { area = "Identity", userId = user.Id, email, code = EmailedLinks.Encode(code) },
            site.Value);
        await emailSender.SendEmailAsync(email, CustomerEmails.EmailChangeSubject, CustomerEmails.EmailChangeBody(link));
        TempData.Success($"Check {email} and open the link to finish.");
        return RedirectToPage();
    }

    /// <summary>Sends the link that confirms the address they have now, from the notice on the account pages.</summary>
    public async Task<IActionResult> OnPostConfirmAsync(string? returnUrl)
    {
        if (await userManager.GetUserAsync(User) is not { } user)
        {
            return NotFound();
        }

        if (await confirmations.SendAsync(user, Url) is { } sent)
        {
            TempData.Success(sent);
        }

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage("./Index");
    }

    private IActionResult Show(IdentityUser user)
    {
        CurrentEmail = user.Email;
        return Page();
    }
}
