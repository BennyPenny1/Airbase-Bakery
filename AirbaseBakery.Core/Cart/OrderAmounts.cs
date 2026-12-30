namespace AirbaseBakery.Core.Cart;

/// <summary>
/// How many of a bake one order can have. This is the only place that decides it, for the shop, the cart, requests and
/// the owner's forms. Orders start at the smallest order and go up by the set size: a smallest order of 6 in sets of 4 is
/// 6, 10, 14. Without a smallest order they start at one set.
/// </summary>
public sealed record OrderAmounts
{
    public static readonly OrderAmounts Any = new(null, null);

    /// <param name="smallest">The owner's smallest order. Blank, 0 or 1 means one set.</param>
    /// <param name="sets">Blank when it isn't sold in sets.</param>
    public OrderAmounts(int? smallest, int? sets)
    {
        Sets = Math.Clamp(sets ?? 1, 1, CartLimits.MaxQuantityPerProduct);
        Smallest = smallest is > 1 ? Math.Min(smallest.Value, CartLimits.MaxQuantityPerProduct) : Sets;
    }

    /// <summary>How much each step up adds.</summary>
    public int Sets { get; }

    /// <summary>The fewest anyone can buy, where the steps start.</summary>
    public int Smallest { get; }

    /// <summary>Whether the owner chose where orders start, instead of at one set.</summary>
    public bool HasSmallest => Smallest != Sets;

    /// <summary>
    /// The amounts for a private pickup: the owner's own numbers for those, and these where one is blank. This smallest order
    /// is raised to one set when the sets for private pickups are bigger.
    /// </summary>
    public OrderAmounts ForPrivatePickup(int? smallest, int? sets)
    {
        int step = sets ?? Sets;
        return new OrderAmounts(smallest ?? (HasSmallest ? Math.Max(Smallest, step) : null), step);
    }

    /// <summary>What someone gets who asks for this many: never less, and always an amount they can buy.</summary>
    public int AtLeast(int quantity) => Smallest + More(quantity - Smallest);

    /// <summary>How many to add to an order to have at least this many more.</summary>
    public int More(int quantity) => (Math.Max(0, quantity) + Sets - 1) / Sets * Sets;

    /// <summary>The biggest amount up to this many. 0 when even the smallest order is more.</summary>
    public int UpTo(int quantity) => quantity < Smallest ? 0 : quantity - (quantity - Smallest) % Sets;

    /// <summary>The most one order can have within these limits, such as what's left. 0 when nobody can buy any, so it's sold out.</summary>
    public int Most(params ReadOnlySpan<int?> limits)
    {
        int cap = CartLimits.MaxQuantityPerProduct;
        foreach (int? limit in limits)
        {
            cap = Math.Min(cap, limit ?? cap);
        }

        return UpTo(cap);
    }

    /// <summary>Every amount one order can have, up to this many.</summary>
    public IEnumerable<int> Choices(int most)
    {
        for (int amount = Smallest; amount <= most; amount += Sets)
        {
            yield return amount;
        }
    }

    /// <summary>Why nobody can order this many, or null when they can.</summary>
    public string? WhyNot(string bake, int quantity) =>
        quantity < Smallest && HasSmallest ? $"The smallest order of {bake} is {Smallest}, so {quantity} doesn't work."
        : UpTo(quantity) == quantity ? null
        : IsFullSets ? $"{bake} is sold in sets of {Sets}, so {quantity} doesn't work."
        : $"{bake} starts at {Smallest} and goes up by {Sets}, so {quantity} doesn't work.";

    /// <summary>For customers, beside the price: "sets of 2 · minimum 6". Null when they can buy any amount.</summary>
    public string? Note => (Sets > 1, HasSmallest) switch
    {
        (true, true) => $"sets of {Sets} · minimum {Smallest}",
        (true, false) => $"sets of {Sets}",
        (false, true) => $"minimum {Smallest}",
        _ => null
    };

    private bool IsFullSets => Smallest % Sets == 0;

    /// <summary>For the owner: what these numbers let customers buy, such as "Customers can order 6, 8, 10 and so on."</summary>
    public string InWords(params ReadOnlySpan<int?> limits)
    {
        int most = Most(limits);
        if (most == 0)
        {
            return $"Nobody can buy it, because the smallest order is {Smallest}.";
        }

        bool isLimited = most < UpTo(CartLimits.MaxQuantityPerProduct);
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

    /// <summary>A bake on a pickup date, with the most of it one order can have and the most there is of it.</summary>
    public readonly record struct Offered(OrderAmounts Amounts, int? PerOrder = null, int? Stock = null);

    /// <summary>
    /// What to make instead when orders of these bakes can never add up to exactly this many, such as "12 or 14". One bake
    /// can fill what another leaves over. Null when they can, or when the bakes' own limits stop orders before it.
    /// More than a pickup date can have isn't looked at: the form refuses that.
    /// </summary>
    public static string? InsteadOfTotal(int total, params IReadOnlyCollection<Offered> bakes)
    {
        if (bakes.Count == 0 || total is < 1 or > CartLimits.MaxPerPickupDate || (bakes.All(b => b.Stock is not null) && bakes.Sum(b => (long)b.Stock!.Value) < total))
        {
            return null;
        }

        // Two of the biggest orders past it is always far enough to find the next one that works.
        bool[] works = Totals(total + 2 * CartLimits.MaxQuantityPerProduct, bakes);
        if (works[total])
        {
            return null;
        }

        int less = Array.FindLastIndex(works, total, n => n);
        int more = Array.FindIndex(works, total, n => n);
        return (less > 0, more > 0) switch
        {
            (true, true) => $"{less} or {more}",
            (true, false) => $"{less}",
            (false, true) => $"{more}",
            _ => null
        };
    }

    /// <summary>Which totals up to this one some mix of orders adds up to.</summary>
    private static bool[] Totals(int upTo, IReadOnlyCollection<Offered> bakes)
    {
        var works = new bool[upTo + 1];
        works[0] = true;
        foreach (Offered bake in bakes)
        {
            int most = bake.Amounts.Most(bake.PerOrder, bake.Stock);
            int stock = bake.Stock ?? upTo;
            // The fewest of this bake each total needs, so its own stock isn't passed.
            var used = new int[upTo + 1];
            for (int total = 1; total <= upTo; total++)
            {
                used[total] = works[total] ? 0 : int.MaxValue;
                for (int order = bake.Amounts.Smallest; order <= most && order <= total && used[total] > 0; order += bake.Amounts.Sets)
                {
                    if (used[total - order] is var before && before <= stock - order)
                    {
                        used[total] = Math.Min(used[total], before + order);
                    }
                }
            }

            for (int total = 1; total <= upTo; total++)
            {
                works[total] = used[total] != int.MaxValue;
            }
        }

        return works;
    }
}
