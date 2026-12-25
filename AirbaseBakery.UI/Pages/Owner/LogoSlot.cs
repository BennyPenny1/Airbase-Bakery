namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>One logo the owner can replace on the theme page.</summary>
/// <param name="Where">Says where the site shows it.</param>
/// <param name="CurrentUrl">The owner's own picture, or null while the built-in one is used.</param>
/// <param name="BuiltIn">The drawing in <c>icons.svg</c> used until then.</param>
/// <param name="Aspect">Width divided by height.</param>
public sealed record LogoSlot(
    string Name,
    string FileField,
    string RemoveField,
    string Title,
    string Where,
    string? CurrentUrl,
    string BuiltIn,
    string Shape,
    int Aspect,
    int ExportWidth,
    string SizeLimit);
