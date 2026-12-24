using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account;

[AllowAnonymous]
public class RegisterModel(
    UserManager<IdentityUser> userManager,
    IUserStore<IdentityUser> userStore,
    SignInManager<IdentityUser> signInManager,
    StoreDbContext db,
    PickupBroadcastService broadcast,
    TimeProvider clock,
    ILogger<RegisterModel> logger) : PageModel
{
    private readonly IUserEmailStore<IdentityUser> emailStore = (IUserEmailStore<IdentityUser>)userStore;

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? ReturnUrl { get; set; }

    public class InputModel
    {
        [Required(ErrorMessage = "Enter your name.")]
        [StringLength(120)]
        [Display(Name = "Your name")]
        public string FullName { get; set; } = string.Empty;

        [Required]
        [EmailAddress]
        [Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;

        [Required]
        [StringLength(100, ErrorMessage = "The {0} must be at least {2} and at most {1} characters long.", MinimumLength = 10)]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; } = string.Empty;

        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [Compare("Password", ErrorMessage = "The password and confirmation password do not match.")]
        public string ConfirmPassword { get; set; } = string.Empty;

        [Display(Name = "Email me when new pickup dates open")]
        public bool NotifyNewPickupDates { get; set; } = true;
    }

    public void OnGet(string? returnUrl = null)
    {
        ReturnUrl = returnUrl;
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        returnUrl ??= Url.Content("~/");
        ReturnUrl = returnUrl;

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var user = new IdentityUser();
        await userStore.SetUserNameAsync(user, Input.Email.Trim(), CancellationToken.None);
        await emailStore.SetEmailAsync(user, Input.Email.Trim(), CancellationToken.None);
        IdentityResult result = await userManager.CreateAsync(user, Input.Password);

        if (result.Succeeded)
        {
            logger.LogInformation("User created a new account with password.");

            db.CustomerProfiles.Add(new CustomerProfile
            {
                UserId = user.Id,
                FullName = Input.FullName.Trim(),
                UpdatedAt = clock.GetUtcNow()
            });
            await db.SaveChangesAsync();

            if (Input.NotifyNewPickupDates && !string.IsNullOrWhiteSpace(user.Email))
            {
                await broadcast.SubscribeAsync(user.Email, user.Id);
            }

            await signInManager.SignInAsync(user, isPersistent: false);
            return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : LocalRedirect("~/");
        }

        foreach (IdentityError error in result.Errors)
        {
            ModelState.AddModelError(string.Empty, error.Description);
        }

        return Page();
    }
}
