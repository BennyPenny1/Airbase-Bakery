using System.Globalization;
using AirbaseBakery.UI.Pages.Owner;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>
/// The "Where the money goes" picture: how people paid, joined into sales, then split into what is kept and what each
/// kind of cost took. finance-flow.js draws it from left to right in the order given here.
/// </summary>
public sealed record MoneyFlow(IReadOnlyList<MoneyFlow.Node> Nodes, IReadOnlyList<MoneyFlow.Link> Links, string ShareOf)
{
    public const string Sales = "Sales";
    public const string Costs = "Costs";
    public const string Kept = "What you keep";
    public const string Uncovered = "Uncovered costs";

    /// <param name="FoldWhenNarrow">Left out on a phone, where its neighbors are joined directly.</param>
    public sealed record Node(string Label, long Cents, string Amount, string Share, string Color, bool FoldWhenNarrow);

    /// <summary>Money moving between two nodes, given by their place in <see cref="Nodes"/>.</summary>
    public sealed record Link(int From, int To, long Cents, string Amount, string Share);

    public static MoneyFlow Build(IEnumerable<KeyValuePair<string, long>> salesByMethod, IEnumerable<KeyValuePair<string, long>> costsByKind)
    {
        List<KeyValuePair<string, long>> methods = LargestFirst(salesByMethod);
        List<KeyValuePair<string, long>> kinds = LargestFirst(costsByKind);
        long sales = methods.Sum(m => m.Value);
        long costs = kinds.Sum(k => k.Value);
        long whole = Math.Max(sales, costs);
        bool isLoss = costs > sales;

        var nodes = new List<Node>();
        var links = new List<Link>();

        int Add(string label, long cents, string color, bool fold = false)
        {
            nodes.Add(new Node(label, cents, Format.Money(cents), Share(cents, whole), color, fold));
            return nodes.Count - 1;
        }

        void Join(int from, int to, long cents) => links.Add(new Link(from, to, cents, Format.Money(cents), Share(cents, whole)));

        for (int i = 0; i < methods.Count; i++)
        {
            Add(methods[i].Key, methods[i].Value, FinancialsModel.FlowColor(i));
        }

        int salesNode = -1;
        if (sales > 0)
        {
            salesNode = Add(Sales, sales, "var(--color-primary)", fold: isLoss);
            for (int i = 0; i < methods.Count; i++)
            {
                Join(i, salesNode, methods[i].Value);
            }
        }

        int uncoveredNode = isLoss ? Add(Uncovered, costs - sales, "var(--color-error)") : -1;
        if (sales > costs)
        {
            Join(salesNode, Add(Kept, sales - costs, "var(--color-secondary)"), sales - costs);
        }

        if (costs > 0)
        {
            // One kind of cost needs no total in front of it.
            int costsNode = kinds.Count == 1
                ? Add(kinds[0].Key, costs, FinancialsModel.FlowColor(0, besideProfit: true))
                : Add(Costs, costs, "var(--color-muted)", fold: !isLoss);
            if (sales > 0)
            {
                Join(salesNode, costsNode, Math.Min(sales, costs));
            }

            if (isLoss)
            {
                Join(uncoveredNode, costsNode, costs - sales);
            }

            for (int i = 0; kinds.Count > 1 && i < kinds.Count; i++)
            {
                Join(costsNode, Add(kinds[i].Key, kinds[i].Value, FinancialsModel.FlowColor(i, besideProfit: true)), kinds[i].Value);
            }
        }

        return new MoneyFlow(nodes, links, isLoss ? "costs" : "sales");
    }

    private static List<KeyValuePair<string, long>> LargestFirst(IEnumerable<KeyValuePair<string, long>> amounts) =>
        amounts.Where(a => a.Value > 0).OrderByDescending(a => a.Value).ToList();

    private static string Share(long cents, long whole)
    {
        decimal percent = cents * 100m / whole;
        return percent < 0.1m ? "<0.1%" : percent.ToString("0.#", CultureInfo.InvariantCulture) + "%";
    }
}
