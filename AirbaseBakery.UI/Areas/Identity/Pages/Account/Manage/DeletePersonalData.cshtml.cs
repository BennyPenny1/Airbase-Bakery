using AirbaseBakery.Core.Security;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AirbaseBakery.UI.Areas.Identity.Pages.Account.Manage;

/// <summary>Deletes the signed-in customer's account after they type their password.</summary>
public class DeletePersonalDataModel(
    UserManager<IdentityUser> userManager,
    SignInManager<IdentityUser> signInManager,
    AccountData accountData,
    ILogger<DeletePersonalDataModel> logger) : PageModel
{
    public int UpcomingOrders { get; private set; }

    /// <summary>
    /// The owner's account can't be deleted: nobody else could run the bakery. Read from the database, because the
    /// signed-in user has no owner role while viewing the site as a customer.
    /// </summary>
    public bool IsOwner { get; private set; }

    public async Task<IActionResult> OnGetAsync() =>
        await userManager.GetUserAsync(User) is { } user ? await ShowAsync(user) : NotFound();

    public async Task<IActionResult> OnPostAsync(string? password)
    {
        if (await userManager.GetUserAsync(User) is not { } user)
        {
            return NotFound();
        }

        if (await userManager.IsInRoleAsync(user, Roles.Owner) || !await signInManager.ConfirmPasswordAsync(user, password, ModelState))
        {
            return await ShowAsync(user);
        }

        IdentityResult result = await accountData.DeleteAsync(user);
        if (!result.Succeeded)
        {
            logger.LogError("An account could not be deleted: {Errors}", string.Join(", ", result.Errors.Select(e => e.Code)));
            ModelState.AddModelError(string.Empty, result.Errors.FirstOrDefault(e => e.Code == AccountData.StillPaying)?.Description ?? "Your account couldn't be deleted. Please try again.");
            return await ShowAsync(user);
        }

        await signInManager.SignOutAsync();
        logger.LogInformation("A customer deleted their account");
        TempData.Success("Your account is deleted. Thanks for ordering from us.");
        return RedirectToPage("/Index", new { area = "" });
    }

    private async Task<IActionResult> ShowAsync(IdentityUser user)
    {
        IsOwner = await userManager.IsInRoleAsync(user, Roles.Owner);
        UpcomingOrders = await accountData.UpcomingOrdersAsync(user);
        return Page();
    }
}
