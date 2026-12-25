using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>What people read when an account can't be created or changed, in place of Identity's stock messages.</summary>
public sealed class PlainIdentityErrors : IdentityErrorDescriber
{
    private const string EmailTaken = "There's already an account with this email. Sign in instead, or reset your password if you forgot it.";
    private const string EmailWrong = "That doesn't look like an email address.";
    private const string TryAgain = "That didn't save. Please try again.";

    public override IdentityError DefaultError() => Error(nameof(DefaultError), TryAgain);
    public override IdentityError ConcurrencyFailure() => Error(nameof(ConcurrencyFailure), TryAgain);
    public override IdentityError InvalidToken() => Error(nameof(InvalidToken), "This link has expired. Ask for a new one.");
    public override IdentityError PasswordMismatch() => Error(nameof(PasswordMismatch), "That password isn't right.");

    // The email is also the username, so Identity reports each problem with it twice.
    public override IdentityError DuplicateUserName(string userName) => Error(nameof(DuplicateUserName), EmailTaken);
    public override IdentityError DuplicateEmail(string email) => Error(nameof(DuplicateEmail), EmailTaken);
    public override IdentityError InvalidUserName(string? userName) => Error(nameof(InvalidUserName), EmailWrong);
    public override IdentityError InvalidEmail(string? email) => Error(nameof(InvalidEmail), EmailWrong);

    public override IdentityError PasswordTooShort(int length) => Error(nameof(PasswordTooShort), $"Use at least {length} characters.");
    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => Error(nameof(PasswordRequiresUniqueChars), "Use a wider mix of characters.");
    public override IdentityError PasswordRequiresNonAlphanumeric() => Error(nameof(PasswordRequiresNonAlphanumeric), "Add a symbol, such as ! or ?.");
    public override IdentityError PasswordRequiresDigit() => Error(nameof(PasswordRequiresDigit), "Add a number.");
    public override IdentityError PasswordRequiresLower() => Error(nameof(PasswordRequiresLower), "Add a lowercase letter.");
    public override IdentityError PasswordRequiresUpper() => Error(nameof(PasswordRequiresUpper), "Add an uppercase letter.");

    private static IdentityError Error(string code, string description) => new() { Code = code, Description = description };
}

public static class IdentityResultExtensions
{
    /// <summary>Shows password problems beside the password box and anything else above the form, each once.</summary>
    public static void AddIdentityErrors(this ModelStateDictionary modelState, IdentityResult result, string passwordField)
    {
        foreach (var group in result.Errors.GroupBy(e => e.Code.StartsWith("Password", StringComparison.Ordinal) ? passwordField : string.Empty))
        {
            // One line per place, because a field only shows its first message.
            modelState.AddModelError(group.Key, string.Join(" ", group.Select(e => e.Description).Distinct()));
        }
    }
}
