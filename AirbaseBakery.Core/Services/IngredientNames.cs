using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <summary>Tells whether two ingredients are the same one, and which aisle a new one is in.</summary>
public static partial class IngredientNames
{
    /// <summary>The known name this one means, ignoring case and a plural s, or null when it is new.</summary>
    public static string? KnownName(string name, IEnumerable<string> known) => known.FirstOrDefault(k => IsSame(k, name));

    public static bool IsSame(string a, string b) => string.Equals(Singular(a), Singular(b), StringComparison.OrdinalIgnoreCase);

    private static string Singular(string name) => name.Trim().TrimEnd('s', 'S');

    /// <summary>The aisle a new ingredient is most likely in.</summary>
    public static string GuessCategory(string name) =>
        FlavoringPattern().IsMatch(name) ? IngredientCategories.Flavorings
        : DairyPattern().IsMatch(name) && !NotDairyPattern().IsMatch(name) ? IngredientCategories.Dairy
        : IngredientCategories.Baking;

    [GeneratedRegex(@"\b(?:cinnamon|vanilla|nutmeg|salt|spices?|allspice|cloves?|ginger|cardamom|pepper|extract|flavou?ring|zest)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FlavoringPattern();

    [GeneratedRegex(@"\b(?:milk|buttermilk|butter|cream|cheese|yogh?urt|half and half|eggs?|yolks?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DairyPattern();

    [GeneratedRegex(@"\b(?:(?:peanut|almond|cocoa) butter|cream of tartar)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotDairyPattern();
}
