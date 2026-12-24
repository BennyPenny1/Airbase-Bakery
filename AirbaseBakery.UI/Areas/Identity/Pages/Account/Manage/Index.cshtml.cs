using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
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
    TimeProvider clock) : PageModel
{
    public string Username { get; set; } = string.Empty;

    [TempData]
    public string? StatusMessage { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public class InputModel
    {
        [Required(ErrorMessage = "Enter your name.")]
        [StringLength(120)]
        [Display(Name = "Your name")]
        public string FullName { get; set; } = string.Empty;

        [Phone]
        [Display(Name = "Phone number")]
        public string? PhoneNumber { get; set; }
    }

    private async Task LoadAsync(IdentityUser user)
    {
        Username = await userManager.GetUserNameAsync(user) ?? string.Empty;
        string? phoneNumber = await userManager.GetPhoneNumberAsync(user);
        CustomerProfile? profile = await db.CustomerProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == user.Id);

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
            IdentityResult setPhone = await userManager.SetPhoneNumberAsync(user, Input.PhoneNumber);
            if (!setPhone.Succeeded)
            {
                StatusMessage = "Error: Unexpected error when trying to set phone number.";
                return RedirectToPage();
            }
        }

        await signInManager.RefreshSignInAsync(user);
        StatusMessage = "Your profile has been updated.";
        return RedirectToPage();
    }
}
