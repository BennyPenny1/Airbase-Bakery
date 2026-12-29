namespace AirbaseBakery.Core.Cart;

/// <summary>
/// How many of a bake one order can have. This is the only place that decides it, for the shop, the cart, requests and
/// the owner's forms. What it's sold in sets of comes first: one set is the least anyone can buy. The owner can ask for a
/// bigger smallest order on top of that.
/// </summary>
public sealed record OrderAmounts
{
    public static readonly OrderAmounts Any = new(null, null);

    /// <param name="smallest">The owner's smallest order. Blank, 0 or 1 means one set.</param>
    /// <param name="sets">Blank when it isn't sold in sets.</param>
    public OrderAmounts(int? smallest, int? sets)
    {
        Sets = Math.Clamp(sets ?? 1, 1, CartLimits.MaxQuantityPerProduct);
        Smallest = Math.Min(Up(Math.Max(smallest ?? 1, 1)), Down(CartLimits.MaxQuantityPerProduct));
    }

    public int Sets { get; }

    /// <summary>The fewest anyone can buy. Always full sets.</summary>
    public int Smallest { get; }

    /// <summary>Whether the owner asks for more than one set.</summary>
    public bool HasSmallest => Smallest > Sets;

    /// <summary>The next full sets from here.</summary>
    public int Up(int quantity) => (quantity + Sets - 1) / Sets * Sets;

    /// <summary>The full sets that fit in this many.</summary>
    public int Down(int quantity) => quantity / Sets * Sets;

    /// <summary>What someone gets who asks for this many: never less, and always an amount they can buy.</summary>
    public int AtLeast(int quantity) => Math.Max(Smallest, Up(quantity));

    /// <summary>The most one order can have within these limits, such as what's left. 0 when nobody can buy any, so it's sold out.</summary>
    public int Most(params ReadOnlySpan<int?> limits)
    {
        int cap = CartLimits.MaxQuantityPerProduct;
        foreach (int? limit in limits)
        {
            cap = Math.Min(cap, limit ?? cap);
        }

        return cap < Smallest ? 0 : Down(cap);
    }

    /// <summary>Why nobody can order this many, or null when they can.</summary>
    public string? WhyNot(string bake, int quantity) =>
        quantity < Smallest && HasSmallest ? $"The smallest order of {bake} is {Smallest}, so {quantity} doesn't work."
        : Down(quantity) != quantity ? $"{bake} is sold in sets of {Sets}, so {quantity} doesn't work."
        : null;

    /// <summary>What to type instead of a limit that isn't full sets, such as "4 or 8". Null when it is fine.</summary>
    public string? Instead(int limit) =>
        Down(limit) == limit ? null
        : Down(limit) == 0 ? $"{Sets}"
        : Up(limit) > CartLimits.MaxQuantityPerProduct ? $"{Down(limit)}"
        : $"{Down(limit)} or {Up(limit)}";

    /// <summary>For customers, beside the price: "sets of 2 · minimum 6". Null when they can buy any amount.</summary>
    public string? Note => (Sets > 1, HasSmallest) switch
    {
        (true, true) => $"sets of {Sets} · minimum {Smallest}",
        (true, false) => $"sets of {Sets}",
        (false, true) => $"minimum {Smallest}",
        _ => null
    };

    /// <summary>For the owner: what these numbers let customers buy, such as "Customers can order 6, 8, 10 and so on."</summary>
    public string InWords(params ReadOnlySpan<int?> limits)
    {
        int most = Most(limits);
        if (most == 0)
        {
            return $"Nobody can buy it, because the smallest order is {Smallest}.";
        }

        bool isLimited = most < Down(CartLimits.MaxQuantityPerProduct);
        if (this == Any)
        {
            return isLimited ? $"Customers can order up to {most}." : "Customers can order any amount.";
        }

        int choices = (most - Smallest) / Sets + 1;
        var first = Enumerable.Range(0, Math.Min(choices, choices > 4 ? 3 : 4)).Select(i => Smallest + i * Sets).ToList();
        return choices > 4 ? $"Customers can order {string.Join(", ", first)} and so on{(isLimited ? $", up to {most}" : null)}."
            : choices == 1 ? $"Customers can only order {Smallest}."
            : $"Customers can order {string.Join(", ", first.SkipLast(1))} or {first[^1]}.";
    }
}
