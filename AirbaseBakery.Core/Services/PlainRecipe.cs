using System.Globalization;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <summary>Reads a pasted recipe with simple rules: one ingredient per line, starting with how much.</summary>
public static partial class PlainRecipe
{
    private const int LongestIngredient = 8; // words; anything longer is a sentence

    private static readonly Dictionary<string, string> Fractions = new()
    {
        ["½"] = "1/2", ["¼"] = "1/4", ["¾"] = "3/4", ["⅓"] = "1/3", ["⅔"] = "2/3",
        ["⅛"] = "1/8", ["⅜"] = "3/8", ["⅝"] = "5/8", ["⅞"] = "7/8"
    };

    /// <param name="withParts">Starts a new part at a heading such as "For the dough:".</param>
    public static RecipeRead Read(string text, IReadOnlyCollection<PantryItem> known, bool withParts = false)
    {
        int? rolls = null;
        var lines = new List<RecipeReadLine>();
        var skipped = new List<string>();
        var parts = new List<RecipeReadPart>();
        List<RecipeReadLine> current = lines;
        foreach (string raw in text.Split('\n'))
        {
            string line = Simplify(raw);
            int? makes = Makes(line);
            if (withParts && HeadingPattern().Match(NotesPattern().Replace(line, " ").Trim()) is { Success: true } heading && heading.Groups["kind"].Success)
            {
                current = [];
                string? name = heading.Groups["name"].Value.TrimToNull();
                parts.Add(new RecipeReadPart(KindOf(heading.Groups["kind"].Value), name, makes, null, false, current));
            }
            else if (makes is not null)
            {
                rolls ??= makes;
            }
            else if (ReadLine(line, known) is { } ingredient)
            {
                current.Add(ingredient);
            }
            else if (LooksLikeIngredient(line) || known.Any(k => IsSame(k.Name, line)))
            {
                skipped.Add(line);
            }
        }

        return new RecipeRead(rolls, parts.Where(p => p.Lines.Count > 0).ToList(), lines, skipped);
    }

    /// <summary>How many a line such as "Makes 2 dozen" says, or null when it says nothing about that.</summary>
    private static int? Makes(string line)
    {
        Match makes = RollsPattern().Match(line);
        decimal count = makes.Success ? Number(makes.Groups["count"].Value) * (makes.Groups["dozen"].Success ? 12 : 1) : 0;
        return count is >= 1 and <= RecipeReader.MaxRolls ? (int)count : null;
    }

    private static string KindOf(string word) => word.ToLowerInvariant() switch
    {
        "dough" => RecipePartKinds.Dough,
        "filling" => RecipePartKinds.Filling,
        "icing" or "frosting" or "glaze" => RecipePartKinds.Icing,
        _ => RecipePartKinds.Topping
    };

    /// <summary>The known name this one means, ignoring case and a plural s, or null when it is new.</summary>
    public static string? KnownName(string name, IEnumerable<string> known) => known.FirstOrDefault(k => IsSame(k, name));

    public static bool IsSame(string a, string b) => string.Equals(Singular(a), Singular(b), StringComparison.OrdinalIgnoreCase);

    private static string Singular(string name) => name.Trim().TrimEnd('s', 'S');

    /// <summary>A line that couldn't be read, but that the owner should know about: "pinch of salt", or an amount with a unit.</summary>
    private static bool LooksLikeIngredient(string line)
    {
        Match amount = AmountPattern().Match(NotesPattern().Replace(line, " ").Trim());
        string rest = amount.Groups["rest"].Value;
        string[] words = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return amount.Success
            ? words.Length > 1 && Measures.IsKnown(words[0]) && !NotFoodPattern().IsMatch(string.Join(' ', words.Skip(1)))
            : line.Split(' ').Length <= LongestIngredient && NoAmountPattern().IsMatch(line);
    }

    private static string Simplify(string line)
    {
        foreach ((string sign, string digits) in Fractions)
        {
            line = line.Replace(sign, $" {digits}");
        }

        // Bullets go too, but not a leading ".5".
        line = line.Replace('⁄', '/').Trim().TrimStart('-', '*', '•', '·', '–', '—', '□', '☐', '▢').Trim();
        line = MixedNumberPattern().Replace(line, "$1 $2");
        // "a cup of sugar", "one egg", but not "one bowl".
        line = NumberWordPattern().Replace(line, m => NumberWords[m.Groups["number"].Value.ToLowerInvariant()] + " ");
        // "Flour: 2 cups"
        return AmountLastPattern().Match(line) is { Success: true } last && Measures.IsKnown(last.Groups["unit"].Value)
            ? $"{last.Groups["amount"].Value} {last.Groups["unit"].Value} {last.Groups["name"].Value}"
            : line;
    }

    private static RecipeReadLine? ReadLine(string line, IReadOnlyCollection<PantryItem> known)
    {
        line = NotesPattern().Replace(line, " ");
        // "1. Mix" is a step, but some recipes number their ingredients: "1. 2 cups flour".
        line = NumberingPattern().Replace(line, string.Empty).Trim();
        Match match = AmountPattern().Match(line);
        if (!match.Success || Amount(match) is not (> 0 and <= RecipeReader.MaxQuantity) || line.EndsWith(':'))
        {
            return null;
        }

        string[] words = match.Groups["rest"].Value.Split(',')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int unitWords = words.Length > 1 && Measures.IsKnown($"{words[0]} {words[1]}") ? 2
            : words.Length > 0 && Measures.IsKnown(words[0]) ? 1 : 0;
        string unit = unitWords == 0 ? "each" : Measures.Tidy(string.Join(' ', words.Take(unitWords)));
        string name = string.Join(' ', words.Skip(unitWords)).TrimEnd('.', ';', ':');
        decimal quantity = Amount(match);
        // "1 cup plus 2 tbsp milk"
        if (MorePattern().Match(name) is { Success: true } more && Measures.IsKnown(more.Groups["unit"].Value))
        {
            name = more.Groups["name"].Value;
            if (Measures.Convert(Number(more.Groups["amount"].Value), more.Groups["unit"].Value, unit, name) is not { } extra)
            {
                return null;
            }

            quantity = Math.Round(quantity + extra, 3);
        }

        name = EggSizePattern().Replace(OfPattern().Replace(name, string.Empty), string.Empty).Trim();
        if (name.Length is 0 or > RecipeReader.MaxName || !char.IsLetter(name[0]) || name.Split(' ').Length > LongestIngredient ||
            NotFoodPattern().IsMatch(name))
        {
            return null;
        }

        PantryItem? item = known.FirstOrDefault(k => IsSame(k.Name, name));
        return new RecipeReadLine(item?.Name ?? name, quantity, unit, item?.Category ?? GuessCategory(name));
    }

    /// <summary>The amount, or the higher one of "2-3". Zero when it makes no sense.</summary>
    private static decimal Amount(Match match)
    {
        decimal first = Number(match.Groups["first"].Value);
        if (!match.Groups["second"].Success)
        {
            return first;
        }

        decimal second = Number(match.Groups["second"].Value);
        // "1-1/2" is one and a half, not one to a half.
        return first >= 1 && second < 1 ? first + second : Math.Max(first, second);
    }

    private static decimal Number(string text)
    {
        decimal total = 0;
        foreach (string part in text.Replace(",", string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] sides = part.Split('/');
            decimal top = decimal.Parse(sides[0], CultureInfo.InvariantCulture);
            decimal bottom = sides.Length == 2 ? decimal.Parse(sides[1], CultureInfo.InvariantCulture) : 1;
            if (bottom == 0)
            {
                return 0;
            }

            total += top / bottom;
        }

        return Math.Round(total, 3);
    }

    /// <summary>The aisle a new ingredient is most likely in.</summary>
    public static string GuessCategory(string name) =>
        FlavoringPattern().IsMatch(name) ? IngredientCategories.Flavorings
        : DairyPattern().IsMatch(name) && !NotDairyPattern().IsMatch(name) ? IngredientCategories.Dairy
        : IngredientCategories.Baking;

    [GeneratedRegex(@"\b(?:makes|yields?|serves|servings?)\b\D{0,20}?(?:\d{1,4}\s*(?:-|–|to)\s*)?(?<count>\d{1,4}(?:\s+\d/\d)?)(?!\d|/|\s*(?:x\s*\d|-?inch))(?<dozen>\s*dozen)?|^(?<count>\d{1,4})\s+(?:servings?\b|(?:(?:cinnamon|dinner)\s+)?(?:rolls?|buns?|cookies|biscuits|pieces)\W*$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RollsPattern();

    [GeneratedRegex(@"\([^)]*\)?|\[[^\]]*\]?")]
    private static partial Regex NotesPattern();

    [GeneratedRegex(@"^\d{1,2}[.)]\s+")]
    private static partial Regex NumberingPattern();

    private const string NumberText = @"(?:\d{1,6}\s+\d{1,3}/\d{1,3}|\d{1,3}/\d{1,3}|\d{1,3}(?:,\d{3})+|\d{1,6}(?:\.\d{1,6})?|\.\d{1,6})";

    [GeneratedRegex($@"^(?<first>{NumberText})(?:\s*(?:-|–|—|to)\s*(?<second>{NumberText}))?\s*(?<rest>\D.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AmountPattern();

    [GeneratedRegex(@"^(?:an?\s+)?(?:pinch|dash|handful|splash|sprinkle)\b|\b(?:to taste|as needed|for (?:dusting|rolling|greasing|brushing|the pan))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoAmountPattern();

    private static readonly Dictionary<string, int> NumberWords = new()
    {
        ["a"] = 1, ["an"] = 1, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["eight"] = 8, ["ten"] = 10, ["twelve"] = 12
    };

    [GeneratedRegex(@"^(\d{1,3})\s*(?:and|&|\+)\s*(\d/\d{1,2})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MixedNumberPattern();

    [GeneratedRegex(@"^(?<number>an?|one|two|three|four|five|six|eight|ten|twelve)\s+(?=(?:cups?|tablespoons?|tbsp|teaspoons?|tsp|ounces?|oz|pounds?|lbs?|sticks?|pints?|quarts?|gallons?|dozen|packs?|packets?|box(?:es)?|(?:extra[\s-]large\s+|large\s+|medium\s+|small\s+)?eggs?)\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumberWordPattern();

    [GeneratedRegex($@"^(?<name>[^\W\d][^\d:]{{0,60}}?)\s*:\s*(?<amount>{NumberText})\s*(?<unit>[a-z]+)\.?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AmountLastPattern();

    [GeneratedRegex($@"^(?:plus|and|\+)\s+(?<amount>{NumberText})\s*(?<unit>[a-z]+)\.?\s+(?<name>.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MorePattern();

    [GeneratedRegex(@"^of\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OfPattern();

    [GeneratedRegex(@"^(?:extra[\s-]large|large|medium|small)\s+(?=.*\begg)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EggSizePattern();

    /// <summary>"Dough", "For the filling:" or "Cream cheese icing:", which has a name of its own.</summary>
    [GeneratedRegex(@"^(?:for\s+the\s+|the\s+)?(?<name>(?:[^\W\d][\w&'-]*\s+|&\s+){1,3}(?<kind>dough|filling|icing|frosting|glaze|topping|streusel|drizzle)s?|)(?<kind>dough|filling|icing|frosting|glaze|topping|streusel|drizzle)?s?\s*:?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeadingPattern();

    /// <summary>Times and sizes from the steps.</summary>
    [GeneratedRegex(@"^(?:min(?:ute)?s?|hours?|hrs?|days?|degrees?|inch(?:es)?|f|x\s*\d+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotFoodPattern();

    [GeneratedRegex(@"\b(?:cinnamon|vanilla|nutmeg|salt|spices?|allspice|cloves?|ginger|cardamom|pepper|extract|flavou?ring|zest)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FlavoringPattern();

    [GeneratedRegex(@"\b(?:milk|buttermilk|butter|cream|cheese|yogh?urt|half and half|eggs?|yolks?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DairyPattern();

    [GeneratedRegex(@"\b(?:(?:peanut|almond|cocoa) butter|cream of tartar)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotDairyPattern();
}
