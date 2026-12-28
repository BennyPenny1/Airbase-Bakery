using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>A photo the owner can put at the top of an email.</summary>
public sealed record PhotoChoice(string ImagePath, string Label);

/// <summary>The photo picker of an email form, <c>_EmailPhotos</c>.</summary>
/// <param name="Prefix">The form's input, whose <c>SelectedHeroImage</c> and <c>UploadedHeroImage</c> it fills in.</param>
public sealed record EmailPhotos(string Prefix, string? Selected, IReadOnlyList<PhotoChoice> Choices)
{
    private const int Most = 8;

    /// <summary>The first few bakes, and always the chosen photo.</summary>
    public static EmailPhotos Of(string prefix, string? selected, IEnumerable<Product> bakes)
    {
        List<PhotoChoice> choices = bakes.Where(p => !string.IsNullOrWhiteSpace(p.ImagePath)).Take(Most).Select(p => new PhotoChoice(p.ImagePath!, p.Name)).ToList();
        if (!string.IsNullOrEmpty(selected) && choices.All(c => c.ImagePath != selected))
        {
            choices.Insert(0, new PhotoChoice(selected, "Your photo"));
        }

        return new EmailPhotos(prefix, selected, choices);
    }
}
