using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account.Manage;

[Authorize]
public class IndexModel(
    UserManager<IdentityUser> userManager,
    SignInManager<IdentityUser> signInManager,
    StoreDbContext db,
    AiHelper ai,
    TimeProvider clock) : PageModel
{

    public string? Email { get; private set; }
    public bool HasTwoStep { get; private set; }

    /// <summary>Whether the AI helper is on. Null for customers, who don't have it.</summary>
    public bool? HasAi { get; private set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public class InputModel
    {
        [Required(ErrorMessage = "Enter your name.")]
        [StringLength(120)]
        [Display(Name = "Your name")]
        public string FullName { get; set; } = string.Empty;

        [Phone(ErrorMessage = "That doesn't look like a phone number.")]
        [Display(Name = "Phone number")]
        public string? PhoneNumber { get; set; }
    }

    private async Task LoadAsync(IdentityUser user)
    {
        string? phoneNumber = await userManager.GetPhoneNumberAsync(user);
        CustomerProfile? profile = await db.CustomerProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == user.Id);

        (Email, HasTwoStep) = (user.Email, user.TwoFactorEnabled);
        HasAi = User.IsInRole(Roles.Owner) ? await ai.IsOnAsync(HttpContext.RequestAborted) : null;
        Input = new InputModel
        {
            FullName = profile?.FullName ?? string.Empty,
            PhoneNumber = phoneNumber
        };
    }

    public async Task<IActionResult> OnGetAsync()
    {
        IdentityUser? user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return NotFound($"Unable to load user with ID '{userManager.GetUserId(User)}'.");
        }

        await LoadAsync(user);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        IdentityUser? user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return NotFound($"Unable to load user with ID '{userManager.GetUserId(User)}'.");
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync(user);
            return Page();
        }

        CustomerProfile? profile = await db.CustomerProfiles.FirstOrDefaultAsync(p => p.UserId == user.Id);
        if (profile is null)
        {
            db.CustomerProfiles.Add(new CustomerProfile
            {
                UserId = user.Id,
                FullName = Input.FullName.Trim(),
                UpdatedAt = clock.GetUtcNow()
            });
        }
        else
        {
            profile.FullName = Input.FullName.Trim();
            profile.UpdatedAt = clock.GetUtcNow();
        }
        await db.SaveChangesAsync();

        string? currentPhone = await userManager.GetPhoneNumberAsync(user);
        if (Input.PhoneNumber != currentPhone)
        {
            // Not SetPhoneNumberAsync: that signs out their other devices and stops the notifications there.
            (user.PhoneNumber, user.PhoneNumberConfirmed) = (Input.PhoneNumber, false);
            IdentityResult setPhone = await userManager.UpdateAsync(user);
            if (!setPhone.Succeeded)
            {
                TempData.Error("Your phone number didn't save. Please try again.");
                return RedirectToPage();
            }
        }

        await signInManager.RefreshSignInAsync(user);
        TempData.Success("Saved.");
        return RedirectToPage();
    }
}
