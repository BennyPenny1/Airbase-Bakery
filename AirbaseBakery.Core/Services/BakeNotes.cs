using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <param name="Quantity">How many of the bake the note is for.</param>
public sealed record BakeNote(int Quantity, string Text);

/// <summary>Everything one customer wrote about a bake, in all their orders.</summary>
/// <param name="Quantity">How many of the bake they ordered.</param>
public sealed record CustomerNotes(string Customer, int Quantity, IReadOnlyList<BakeNote> Notes);

/// <summary>What customers wrote, beside the bakes it is about. A note for a whole order shows with every bake in it.</summary>
public static class BakeNotes
{
    public static IReadOnlyList<CustomerNotes> Of(IEnumerable<Order> orders, IReadOnlyDictionary<int, OrderCustomer> customers, Func<OrderItem, bool> isBake) =>
        orders
            .Select(o => (Order: o, Customer: customers.GetValueOrDefault(o.Id, OrderCustomer.Unknown), Items: o.Bakes.Where(isBake).ToList()))
            .Where(o => o.Items.Count > 0)
            // Two people can share a name, and one can spell theirs two ways, so it goes by their email. Orders of nobody known aren't all from one person.
            .GroupBy(o => o.Customer.Email?.Trim().ToLowerInvariant() ?? o.Customer.Name ?? $"#{o.Order.Id}")
            .Select(g => new CustomerNotes(
                g.First().Customer.Label,
                g.Sum(o => o.Items.Sum(i => i.Quantity)),
                g.SelectMany(o => o.Items.SelectMany(i => i.Notes).Select(n => new BakeNote(n.Quantity, n.Text))
                        .Concat(string.IsNullOrWhiteSpace(o.Order.CustomerNotes) ? [] : [new BakeNote(o.Items.Sum(i => i.Quantity), o.Order.CustomerNotes.Trim())]))
                    .GroupBy(n => n.Text, StringComparer.OrdinalIgnoreCase)
                    .Select(n => new BakeNote(n.Sum(x => x.Quantity), n.Key))
                    .ToList()))
            .Where(c => c.Notes.Count > 0)
            .OrderBy(c => c.Customer, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
