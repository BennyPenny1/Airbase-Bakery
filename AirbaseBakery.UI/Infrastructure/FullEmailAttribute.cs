using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>An address mail can reach: a name, an @ and a domain with a dot. [EmailAddress] alone accepts "x@y".</summary>
public sealed class FullEmailAttribute : RegularExpressionAttribute
{
    public FullEmailAttribute() : base(@"^[^\s?&#@]+@[^\s?&#@]+\.[^\s?&#@]+$") =>
        ErrorMessage = "Enter a full email address, like name@example.com.";
}
