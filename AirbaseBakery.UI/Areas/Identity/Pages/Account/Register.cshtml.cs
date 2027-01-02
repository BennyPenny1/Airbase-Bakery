using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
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
    PickupReminders reminders,
    EmailConfirmations confirmations,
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

        [Required(ErrorMessage = "Enter your email.")]
        [FullEmail]
        [StringLength(254, ErrorMessage = "That email is too long.")]
        [Display(Name = "Email")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Choose a password.")]
        [StringLength(100, ErrorMessage = "Use {2} to {1} characters.", MinimumLength = 10)]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your password again.")]
        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [Compare("Password", ErrorMessage = "The two passwords don't match.")]
        public string ConfirmPassword { get; set; } = string.Empty;

        [Display(Name = "Notify me about news and offers")]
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

            if (!string.IsNullOrWhiteSpace(user.Email))
            {
                await broadcast.SetUserSubscriptionAsync(user, Input.NotifyNewPickupDates);
                if (!Input.NotifyNewPickupDates)
                {
                    await reminders.SaveAsync(new PickupReminderChoice { UserId = user.Id, NewsByPhone = false });
                }
            }

            await signInManager.SignInAsync(user, isPersistent: false);
            if (await confirmations.SendAsync(user, Url) is { } sent)
            {
                TempData.Success(sent);
            }

            return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : LocalRedirect("~/");
        }

        ModelState.AddIdentityErrors(result, "Input.Password");
        return Page();
    }
}
