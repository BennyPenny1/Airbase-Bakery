namespace AirbaseBakery.Core.Models;

/// <summary>So many of one thing in a box.</summary>
/// <param name="Id">The order item, or <see cref="Packing.GiftId"/>.</param>
public sealed record PackedItem(int Id, int Quantity);

/// <summary>Something in an order that has to go in a box.</summary>
public sealed record ToPack(int Id, string Name, int Quantity, int? ProductId);

/// <summary>Splits an order over boxes, only to label them. The order itself stays as it is.</summary>
public static class Packing
{
    public const int GiftId = 0;
    public const int MaxBoxes = 50;

    /// <summary>Everything to pack, the free gift last.</summary>
    public static List<ToPack> Contents(Order order)
    {
        List<ToPack> all = order.Bakes.OrderBy(i => i.Id).Select(i => new ToPack(i.Id, i.ProductName, i.Quantity, i.ProductId)).ToList();
        if (order.GiftName is { } gift)
        {
            all.Add(new ToPack(GiftId, $"Gift: {gift}", 1, null));
        }

        return all;
    }

    /// <summary>The boxes without what isn't in the order, more than was ordered, or empty ones.</summary>
    public static List<List<PackedItem>> Clean(Order order, IEnumerable<IEnumerable<PackedItem>?>? boxes)
    {
        Dictionary<int, int> left = Contents(order).ToDictionary(i => i.Id, i => i.Quantity);
        var clean = new List<List<PackedItem>>();
        foreach (IEnumerable<PackedItem>? box in (boxes ?? []).Take(MaxBoxes))
        {
            var items = new List<PackedItem>();
            foreach (PackedItem item in (box ?? []).OfType<PackedItem>().DistinctBy(i => i.Id))
            {
                int quantity = Math.Min(item.Quantity, left.GetValueOrDefault(item.Id));
                if (quantity > 0)
                {
                    items.Add(item with { Quantity = quantity });
                    left[item.Id] -= quantity;
                }
            }

            if (items.Count > 0)
            {
                clean.Add(items);
            }
        }

        return clean;
    }

    /// <summary>What isn't in any of the boxes.</summary>
    public static List<ToPack> Left(Order order, IReadOnlyCollection<List<PackedItem>> boxes) => Contents(order)
        .Select(i => i with { Quantity = i.Quantity - boxes.SelectMany(b => b).Where(p => p.Id == i.Id).Sum(p => p.Quantity) })
        .Where(i => i.Quantity > 0)
        .ToList();
}
