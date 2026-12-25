using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Asks a signed-in customer for their password again before something that matters.</summary>
public static class PasswordConfirmation
{
    /// <summary>Wrong passwords count toward the account's normal lockout, so this can't be used to guess one.</summary>
    public static async Task<bool> ConfirmPasswordAsync(
        this SignInManager<IdentityUser> signIn, IdentityUser user, string? password, ModelStateDictionary modelState)
    {
        Microsoft.AspNetCore.Identity.SignInResult result =
            await signIn.CheckPasswordSignInAsync(user, password ?? string.Empty, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            modelState.AddModelError(string.Empty, result.IsLockedOut
                ? "Too many wrong passwords. Try again in 15 minutes."
                : "That password isn't right.");
        }

        return result.Succeeded;
    }
}
