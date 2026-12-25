namespace AirbaseBakery.Core.Models;

public static class TextExtensions
{
    /// <summary>Typed text without the spaces around it, or null when nothing was typed.</summary>
    public static string? TrimToNull(this string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
