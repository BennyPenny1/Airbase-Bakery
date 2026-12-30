using System.Globalization;

namespace AirbaseBakery.Core.Models;

/// <summary>What one bake can cost, wherever the owner types its price.</summary>
public static class BakePrice
{
    /// <summary>In dollars, as text, for a box's limits and <c>[Range]</c>.</summary>
    public const string Least = "0.50", Most = "100000";

    /// <summary>After a name, such as "Cake: enter a price ...". On its own it is <see cref="Wrong"/>.</summary>
    public const string Limits = "between $0.50 and $100,000";

    public const string Wrong = $"Enter a price {Limits}.";

    public static readonly decimal MostDollars = decimal.Parse(Most, CultureInfo.InvariantCulture);
    private static readonly decimal LeastDollars = decimal.Parse(Least, CultureInfo.InvariantCulture);

    public static bool IsValid(decimal? dollars) => dollars >= LeastDollars && dollars <= MostDollars;
}
