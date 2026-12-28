using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <summary>One thing to make for a pickup date, with everything that goes into it.</summary>
/// <param name="Key">The same ticket for the same number of rolls, so a tick is forgotten when orders change it.</param>
/// <param name="Kind">One of <see cref="RecipePartKinds.All"/>, or null for what only one bake needs.</param>
/// <param name="IsWhole">The bake isn't split into parts, so this is all of it.</param>
/// <param name="Count">How many it is for, such as "38 rolls".</param>
/// <param name="SourceId">The id of the part, or of the bake when there is no <paramref name="Kind"/>.</param>
/// <param name="For">The bakes it is for, and how many rolls of each.</param>
/// <param name="BakeNotes">What is different about it in one of those bakes.</param>
public sealed record BakeTicket(
    string Key,
    int SourceId,
    string? Kind,
    string Name,
    bool IsWhole,
    int Rolls,
    string Count,
    IReadOnlyList<(string Bake, int Rolls)> For,
    IReadOnlyList<(string Name, decimal Amount, string Unit)> Lines,
    string? Steps,
    string? Notes,
    IReadOnlyList<(string Bake, string Note)> BakeNotes)
{
    /// <summary>Its name in links, such as "part-3". Unlike <see cref="Key"/> it stays the same when orders change.</summary>
    public string Anchor => $"{(Kind is null ? "bake" : "part")}-{SourceId}";

    /// <summary>What is left to do for a bake once its dough, filling and icing are made.</summary>
    public bool IsFinish => Kind is null && !IsWhole;

    /// <summary>The dough, filling, icing and topping that are put together in it. Empty for one of those itself.</summary>
    public IReadOnlyList<string> MadeWith { get; init; } = [];

    /// <summary>What kind of thing it is, in words.</summary>
    public string Label => Kind ?? (IsWhole ? "Whole recipe" : Lines.Count == 0 ? "Put it together" : "Only in this bake");
}

/// <summary>Turns the rolls to bake into tickets: how much of each dough, filling and icing to make.</summary>
public static class BakeTickets
{
    /// <param name="bakes">What to bake and how many rolls of it, with recipes and parts loaded.</param>
    /// <param name="isKitchen">Whether each bake gets a ticket of its own even when nothing is written down for it yet.</param>
    public static IReadOnlyList<BakeTicket> Build(IEnumerable<(Product Product, int Rolls)> bakes, bool isKitchen = false)
    {
        List<(Product Product, int Rolls)> ordered = bakes.Where(b => b.Rolls > 0).ToList();
        IEnumerable<BakeTicket> parts = ordered
            .SelectMany(b => b.Product.Parts.Select(part => (Part: part, b.Product, b.Rolls)))
            // Each bake can bring its own copy of the same part.
            .GroupBy(x => x.Part.Id)
            .Select(g => Ticket("part", g.Key, g.First().Part.Kind, g.First().Part.Name, false,
                g.Select(x => (x.Product, x.Rolls)), g.First().Part.Lines, g.First().Part.Steps, g.First().Part.Notes,
                g.Select(x => (x.Product.Name, x.Product.PartLinks.FirstOrDefault(l => l.PartsId == g.Key)?.Note)).ToList()))
            .OrderBy(t => RecipePartKinds.OrderOf(t.Kind));
        IEnumerable<BakeTicket> own = ordered
            .Where(b => isKitchen || b.Product.RecipeIngredients.Count > 0 || b.Product.RecipeSteps is not null || b.Product.RecipeNotes is not null)
            .Select(b => Ticket("bake", b.Product.Id, null, b.Product.Name, b.Product.Parts.Count == 0,
                [(b.Product, b.Rolls)], b.Product.RecipeIngredients, b.Product.RecipeSteps, b.Product.RecipeNotes, []) with
            {
                MadeWith = b.Product.Parts.OrderBy(p => RecipePartKinds.OrderOf(p.Kind)).ThenBy(p => p.Name).Select(p => p.Name).ToList()
            });
        return parts.Concat(own).ToList();
    }

    private static BakeTicket Ticket(
        string source, int id, string? kind, string name, bool isWhole, IEnumerable<(Product Bake, int Rolls)> bakes, IEnumerable<RecipeLine> lines,
        string? steps, string? notes, IReadOnlyList<(string Bake, string? Note)> bakeNotes)
    {
        List<(Product Bake, int Rolls)> with = bakes.OrderByDescending(b => b.Rolls).ToList();
        int rolls = with.Sum(b => b.Rolls);
        return new BakeTicket($"{source}-{id} {rolls}", id, kind, name, isWhole, rolls,
            BakeCount.OfAll(with.Select(b => ((ProductType?)b.Bake.Type, b.Rolls))),
            with.Select(b => (b.Bake.Name, b.Rolls)).ToList(),
            lines.OrderBy(l => l.SortOrder).ThenBy(l => l.Id)
                .Select(l => (l.Name, l.Quantity * rolls / Math.Max(1, l.PerRolls), l.Unit))
                .ToList(),
            steps, notes,
            bakeNotes.Where(n => n.Note is not null).Select(n => (n.Bake, n.Note!)).ToList());
    }
}
