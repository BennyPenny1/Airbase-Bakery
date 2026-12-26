using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>One label per paid order on a pickup date, to print, cut out and stick on the boxes.</summary>
public class LabelsModel(
    StoreDbContext db,
    OrderCustomers customers,
    OrderConfirmationService confirmations) : PageModel
{
    public sealed record BoxLabel(Order Order, string Customer, string Code, string Contents);

    [BindProperty(SupportsGet = true)]
    public DateOnly? Date { get; set; }

    public IReadOnlyList<BoxLabel> Labels { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (Date is not { } date)
        {
            return RedirectToPage("/Owner/Planner");
        }

        List<Order> orders = await db.Orders
            .Include(o => o.Items)
            .Where(o => o.PickupDate == date && o.PaymentStatus == PaymentStatuses.Paid &&
                        FulfillmentStatuses.Open.Contains(o.FulfillmentStatus))
            .ToListAsync(cancellationToken);
        Dictionary<int, OrderCustomer> people = await customers.FindAsync(orders, cancellationToken);
        Dictionary<int, ProductType> types = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Type, cancellationToken);
        var labels = new List<BoxLabel>();
        foreach (Order order in orders)
        {
            labels.Add(new BoxLabel(
                order, people[order.Id].Label, await confirmations.EnsureConfirmationCodeAsync(order, cancellationToken),
                BakeCount.OfOrdered(order.Bakes, types)));
        }

        Labels = labels.OrderBy(l => l.Customer, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Order.Id).ToList();
        return Page();
    }
}
