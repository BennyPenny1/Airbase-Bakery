using System.ComponentModel.DataAnnotations;

namespace AirbaseBakery.Core.Models;

/// <summary>What sort of bake it is. Saved by name, so the order here can change but the names can't. Only the owner sees it for now.</summary>
public enum ProductType
{
    [Display(Name = "Cinnamon roll")]
    CinnamonRoll,

    [Display(Name = "Dinner roll")]
    DinnerRoll,

    [Display(Name = "Cookie")]
    Cookie,

    [Display(Name = "Other")]
    Other
}

/// <summary>What to call a number of bakes, so cookies aren't counted as rolls.</summary>
public static class BakeCount
{
    /// <summary>"1 roll", "24 cookies". Null is something that isn't in the catalog.</summary>
    public static string Of(int number, ProductType? type) => $"{number} {Word(type)}{(number == 1 ? string.Empty : "s")}";

    /// <summary>"30 rolls and 12 cookies", most first.</summary>
    public static string OfAll(IEnumerable<(ProductType? Type, int Number)> bakes)
    {
        List<string> counts = bakes
            .GroupBy(b => Word(b.Type))
            .Select(g => (Number: g.Sum(b => b.Number), g.First().Type))
            .Where(g => g.Number > 0)
            .OrderByDescending(g => g.Number)
            .Select(g => Of(g.Number, g.Type))
            .ToList();
        return counts.Count switch
        {
            0 => "0 bakes",
            1 => counts[0],
            _ => $"{string.Join(", ", counts.Take(counts.Count - 1))} and {counts[^1]}"
        };
    }

    /// <summary>What was ordered, counted by the types the bakes have in the catalog now.</summary>
    public static string OfOrdered(IEnumerable<OrderItem> items, IReadOnlyDictionary<int, ProductType> types) =>
        OfAll(items.Select(i => (i.ProductId is { } id && types.TryGetValue(id, out ProductType type) ? type : (ProductType?)null, i.Quantity)));

    private static string Word(ProductType? type) => type switch
    {
        ProductType.CinnamonRoll or ProductType.DinnerRoll => "roll",
        ProductType.Cookie => "cookie",
        _ => "item"
    };
}
