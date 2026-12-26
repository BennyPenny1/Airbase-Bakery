using System.Text.RegularExpressions;

namespace AirbaseBakery.Core.Services;

/// <summary>Kitchen units, and how to turn one into another: cups of flour into grams, sticks of butter into pounds.</summary>
public static class Measures
{
    private enum Kind { Weight, Volume, Count }

    /// <summary>Grams, millilitres or pieces in one of each unit.</summary>
    private static readonly Dictionary<string, (Kind Kind, decimal Size)> Known = new()
    {
        ["cups"] = (Kind.Volume, 236.588m), ["tbsp"] = (Kind.Volume, 14.7868m), ["tsp"] = (Kind.Volume, 4.92892m),
        ["oz"] = (Kind.Weight, 28.3495m), ["lbs"] = (Kind.Weight, 453.592m), ["g"] = (Kind.Weight, 1m), ["kg"] = (Kind.Weight, 1000m),
        ["ml"] = (Kind.Volume, 1m), ["l"] = (Kind.Volume, 1000m), ["fl oz"] = (Kind.Volume, 29.5735m),
        ["pints"] = (Kind.Volume, 473.176m), ["quarts"] = (Kind.Volume, 946.353m), ["gallons"] = (Kind.Volume, 3785.41m),
        ["sticks"] = (Kind.Weight, 113.398m), ["each"] = (Kind.Count, 1m), ["dozen"] = (Kind.Count, 12m)
    };

    /// <summary>Units offered in recipe forms. "packs" and "boxes" can't be turned into anything else.</summary>
    public static readonly IReadOnlyList<string> Units = [.. Known.Keys, "packs", "boxes"];

    private static readonly Dictionary<string, string> Others = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cup"] = "cups", ["c"] = "cups", ["tablespoon"] = "tbsp", ["tablespoons"] = "tbsp", ["tbsps"] = "tbsp", ["tbs"] = "tbsp",
        ["teaspoon"] = "tsp", ["teaspoons"] = "tsp", ["tsps"] = "tsp", ["ounce"] = "oz", ["ounces"] = "oz",
        ["lb"] = "lbs", ["pound"] = "lbs", ["pounds"] = "lbs", ["gram"] = "g", ["grams"] = "g", ["gr"] = "g",
        ["kilo"] = "kg", ["kilos"] = "kg", ["kilogram"] = "kg", ["kilograms"] = "kg", ["kgs"] = "kg",
        ["milliliter"] = "ml", ["milliliters"] = "ml", ["millilitre"] = "ml", ["millilitres"] = "ml",
        ["liter"] = "l", ["liters"] = "l", ["litre"] = "l", ["litres"] = "l", ["fluid ounce"] = "fl oz", ["fluid ounces"] = "fl oz",
        ["pint"] = "pints", ["pt"] = "pints", ["quart"] = "quarts", ["qt"] = "quarts", ["gallon"] = "gallons", ["gal"] = "gallons",
        ["stick"] = "sticks", ["dozens"] = "dozen", ["pack"] = "packs", ["packet"] = "packs", ["packets"] = "packs", ["box"] = "boxes",
        ["piece"] = "each", ["pieces"] = "each", ["whole"] = "each"
    };

    /// <summary>Grams in a cup, from King Arthur Baking's ingredient weight chart. The first name found in the ingredient counts.</summary>
    private static readonly (string Word, decimal Grams)[] Cups =
    [
        ("whole wheat", 113m), ("flour", 120m), ("brown sugar", 213m), ("powdered sugar", 113m), ("confectioners", 113m), ("icing sugar", 113m),
        ("cinnamon sugar", 200m), ("sugar", 198m), ("peanut butter", 270m), ("cream cheese", 227m), ("sour cream", 227m), ("buttermilk", 227m),
        ("cream of tartar", 144m), ("milk", 227m), ("butter", 226m), ("cream", 227m), ("yogurt", 227m), ("water", 227m), ("oil", 198m),
        ("honey", 336m), ("maple syrup", 312m), ("corn syrup", 312m), ("molasses", 340m), ("cocoa", 84m), ("cornstarch", 112m),
        ("baking powder", 192m), ("baking soda", 288m), ("chocolate chip", 170m), ("walnut", 113m), ("pecan", 114m), ("raisin", 149m),
        ("oat", 89m), ("pumpkin", 227m), ("salt", 288m), ("yeast", 149m), ("vanilla", 224m), ("cinnamon", 125m)
    ];

    /// <summary>The unit as the shop writes it ("Tablespoons" is "tbsp"), or the text itself when it isn't a known one.</summary>
    public static string Tidy(string? unit)
    {
        string text = (unit ?? string.Empty).Trim().TrimEnd('.').Trim();
        string lower = text.ToLowerInvariant();
        return Units.Contains(lower) ? lower : Others.GetValueOrDefault(lower, text);
    }

    public static bool IsKnown(string? unit) => Units.Contains(Tidy(unit));

    /// <summary>How much <paramref name="amount"/> is in another unit, or null when they can't be compared.</summary>
    public static decimal? Convert(decimal amount, string from, string to, string ingredient)
    {
        (from, to) = (Tidy(from), Tidy(to));
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            return amount;
        }

        if (!Known.TryGetValue(from, out var a) || !Known.TryGetValue(to, out var b))
        {
            return null;
        }

        if (a.Kind == b.Kind)
        {
            return amount * a.Size / b.Size;
        }

        if (a.Kind == Kind.Count || b.Kind == Kind.Count || GramsPerCup(ingredient) is not { } grams)
        {
            return null;
        }

        decimal gramsPerMl = grams / 236.588m;
        return a.Kind == Kind.Volume ? amount * a.Size * gramsPerMl / b.Size : amount * a.Size / gramsPerMl / b.Size;
    }

    /// <summary>The unit as it's said with an amount: "1 cup", "2 cups". Nothing for loose pieces such as eggs.</summary>
    public static string UnitFor(decimal amount, string unit)
    {
        unit = Tidy(unit);
        return unit switch
        {
            "each" => string.Empty,
            "boxes" when amount <= 1m => "box",
            "cups" or "pints" or "quarts" or "gallons" or "sticks" or "packs" when amount <= 1m => unit[..^1],
            _ => unit
        };
    }

    private static readonly (decimal Size, string Sign)[] Fractions =
    [
        (0m, ""), (0.125m, "⅛"), (0.25m, "¼"), (1 / 3m, "⅓"), (0.375m, "⅜"), (0.5m, "½"),
        (0.625m, "⅝"), (2 / 3m, "⅔"), (0.75m, "¾"), (0.875m, "⅞"), (1m, "")
    ];

    /// <summary>An amount to measure out in the kitchen, such as "11 ¼ cups". Never rounded by more than 3%.</summary>
    public static string ToMeasure(decimal amount, string unit)
    {
        unit = Tidy(unit);
        bool isSpoonOrCup = unit is "cups" or "tbsp" or "tsp";
        if (isSpoonOrCup || unit is "sticks" or "each" or "dozen" or "packs" or "boxes")
        {
            decimal whole = Math.Floor(amount);
            (decimal size, string sign) = Fractions.MinBy(f => Math.Abs(whole + f.Size - amount));
            decimal near = whole + size;
            if (near > 0m && Math.Abs(near - amount) <= amount * 0.03m)
            {
                string number = size is 0m or 1m ? $"{near:0}" : whole == 0m ? sign : $"{whole:0} {sign}";
                return $"{number} {UnitFor(near, unit)}".TrimEnd();
            }

            // A bit of a cup is easier in spoons.
            if (unit is "cups" or "tbsp")
            {
                return ToMeasure(amount * (unit == "cups" ? 16m : 3m), unit == "cups" ? "tbsp" : "tsp");
            }
        }

        decimal rounded = Math.Round(amount, amount >= 100m ? 0 : amount >= 1m ? 1 : 2, MidpointRounding.AwayFromZero);
        return $"{(rounded == 0m ? "a little" : rounded.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))} {UnitFor(amount, unit)}".TrimEnd();
    }

    private static decimal? GramsPerCup(string ingredient)
    {
        foreach ((string word, decimal grams) in Cups)
        {
            if (Regex.IsMatch(ingredient, $@"\b{word}(?:s|')?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return grams;
            }
        }

        return null;
    }
}
