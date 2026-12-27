using System.Text.Json;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>Labels for the paid orders on a pickup date, one for each box, to print and stick on.</summary>
public class LabelsModel(
    StoreDbContext db,
    OrderCustomers customers,
    OrderConfirmationService confirmations,
    PickupRuns runs) : PageModel
{
    public PickupRun Run { get; private set; } = null!;

    /// <param name="Count">"6 rolls", or empty with only a gift inside.</param>
    public sealed record BoxLabel(IReadOnlyList<ToPack> Items, string Count);

    /// <param name="Left">What isn't in a box yet, when the order is split.</param>
    public sealed record LabeledOrder(Order Order, string Customer, string Code, IReadOnlyList<BoxLabel> Boxes, IReadOnlyList<ToPack> Left);

    [BindProperty(SupportsGet = true)]
    public DateOnly? Date { get; set; }

    /// <summary>Tick only this order's labels. Null ticks them all.</summary>
    [BindProperty(Name = "order", SupportsGet = true)]
    public int? OnlyOrder { get; set; }

    /// <summary>Open the print window straight away.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Print { get; set; }

    public IReadOnlyList<LabeledOrder> Orders { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (Date is not { } date)
        {
            return RedirectToPage("/Owner/Planner");
        }

        Run = await runs.LoadAsync(date, PickupStep.Labels, cancellationToken);
        List<List<Order>> together = Handover.Group(await ToLabel(date).ToListAsync(cancellationToken));
        OnlyOrder = together.FirstOrDefault(g => g.Any(o => o.Id == OnlyOrder))?[0].Id ?? OnlyOrder;
        List<Order> orders = together.Select(Handover.Merge).ToList();
        Dictionary<int, Order> firsts = together.ToDictionary(g => g[0].Id, g => g[0]);
        Dictionary<int, OrderCustomer> people = await customers.FindAsync(orders, cancellationToken);
        Dictionary<int, ProductType> types = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Type, cancellationToken);
        var labeled = new List<LabeledOrder>();
        foreach (Order order in orders)
        {
            List<ToPack> all = Packing.Contents(order);
            List<List<PackedItem>> split = Packing.Clean(order, order.Boxes);
            List<BoxLabel> boxes = split.Count == 0
                ? [LabelOf(all)]
                : split.Select(box => LabelOf(box.Select(p => all.First(i => i.Id == p.Id) with { Quantity = p.Quantity }).ToList())).ToList();
            labeled.Add(new LabeledOrder(
                order, people[order.Id].Label, await confirmations.EnsureConfirmationCodeAsync(firsts[order.Id], cancellationToken),
                boxes, split.Count == 0 ? [] : Packing.Left(order, split)));
        }

        Orders = labeled.OrderBy(l => l.Customer, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Order.Id).ToList();
        return Page();

        BoxLabel LabelOf(IReadOnlyList<ToPack> items)
        {
            List<ToPack> bakes = items.Where(i => i.Id != Packing.GiftId).ToList();
            return new BoxLabel(items, bakes.Count == 0 ? string.Empty : BakeCount.OfAll(bakes.Select(i =>
                (i.ProductId is { } id && types.TryGetValue(id, out ProductType type) ? type : (ProductType?)null, i.Quantity))));
        }
    }

    /// <param name="boxes">Each box's items as JSON. Empty puts it all in one again.</param>
    public async Task<IActionResult> OnPostBoxesAsync(int id, string? boxes, CancellationToken cancellationToken)
    {
        if (Date is not { } date || await ToLabel(date).FirstOrDefaultAsync(o => o.Id == id, cancellationToken) is not { } order)
        {
            return NotFound();
        }

        List<List<PackedItem>?>? posted;
        try
        {
            posted = JsonSerializer.Deserialize<List<List<PackedItem>?>>(string.IsNullOrWhiteSpace(boxes) ? "[]" : boxes, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return BadRequest();
        }

        Order all = Handover.Merge(await Handover.WithAsync(db, order, cancellationToken));
        List<List<PackedItem>> split = Packing.Clean(all, posted);
        // Everything in one box is the same as not split.
        order.Boxes = split.Count == 1 && Packing.Left(all, split).Count == 0 ? [] : split;
        await db.SaveChangesAsync(cancellationToken);
        TempData.Success(order.Boxes.Count == 0 ? $"Order #{id} goes in one box." : $"Order #{id} goes in {order.Boxes.Count} box{(order.Boxes.Count == 1 ? string.Empty : "es")}.");
        return RedirectToPage(null, null, new { date = Format.Iso(date) }, $"order-{id}");
    }

    private IQueryable<Order> ToLabel(DateOnly date) => db.Orders
        .Include(o => o.Items)
        .Where(o => o.PickupDate == date && o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus));
}
