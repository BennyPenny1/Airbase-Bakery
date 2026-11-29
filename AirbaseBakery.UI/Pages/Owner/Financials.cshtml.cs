using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class FinancialsModel(StoreDbContext db, StoreCalendar calendar) : PageModel
{
    [BindProperty]
    public PurchaseInput Input { get; set; } = new();

    public DateOnly Today { get; private set; }
    public List<Purchase> Purchases { get; private set; } = [];
    public List<ProductMargin> Products { get; private set; } = [];
    public long OnlineRevenue { get; private set; }
    public long RecordedRevenue { get; private set; }
    public long BakeCosts => Products.Sum(p => p.CostCents);
    public long OtherExpenses => Purchases.Where(p => !p.IncludedInBakeCosts).Sum(p => p.AmountCents);
    public long EstimatedNet => OnlineRevenue + RecordedRevenue - BakeCosts - OtherExpenses;
    public int MissingCosts => Products.Sum(p => p.MissingCosts);

    private sealed record SaleLine(int? ProductId, string Name, int Quantity, long RevenueCents, int? UnitCostCents);

    public sealed record ProductMargin(string Name, int Units, long RevenueCents, long CostCents, int MissingCosts)
    {
        public long MarginCents => RevenueCents - CostCents;
    }

    public class PurchaseInput
    {
        [Required]
        public DateOnly? Date { get; set; }

        [Required]
        [StringLength(200)]
        public string Description { get; set; } = string.Empty;

        [Required]
        [Range(typeof(decimal), "0.01", "1000000")]
        [Display(Name = "Amount (USD)")]
        public decimal? Amount { get; set; }

        [Display(Name = "Already included in bake costs")]
        public bool IncludedInBakeCosts { get; set; }
    }

    public async Task OnGetAsync()
    {
        Input.Date = calendar.Today;
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostAddPurchaseAsync()
    {
        if (Input.Date > calendar.Today)
        {
            ModelState.AddModelError("Input.Date", "Enter the date you made the purchase.");
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        db.Purchases.Add(
            new Purchase
            {
                Date = Input.Date!.Value,
                AmountCents = (long)Math.Round(Input.Amount!.Value * 100m, MidpointRounding.AwayFromZero),
                Description = Input.Description.Trim(),
                IncludedInBakeCosts = Input.IncludedInBakeCosts
            });
        await db.SaveChangesAsync();
        TempData.Success("Purchase recorded.");
        return RedirectToPage(null, null, null, "purchases");
    }

    public async Task<IActionResult> OnPostDeletePurchaseAsync(int id)
    {
        Purchase? purchase = await db.Purchases.FindAsync(id);
        if (purchase is null)
        {
            return NotFound();
        }

        db.Purchases.Remove(purchase);
        await db.SaveChangesAsync();
        TempData.Success("Purchase deleted.");
        return RedirectToPage(null, null, null, "purchases");
    }

    private async Task LoadAsync()
    {
        Today = calendar.Today;
        Purchases = await db.Purchases.AsNoTracking()
            .OrderByDescending(p => p.Date)
            .ThenByDescending(p => p.Id)
            .ToListAsync();
        List<SaleLine> online = await db.OrderItems.AsNoTracking()
            .Where(i => i.Order.PaymentStatus == PaymentStatuses.Paid)
            .OrderByDescending(i => i.Id)
            .Select(i => new SaleLine(
                i.ProductId,
                i.ProductName,
                i.Quantity,
                (long)i.Quantity * i.UnitPriceCents,
                i.UnitCostCents))
            .ToListAsync();
        List<SaleLine> recorded = await db.ManualPayments.AsNoTracking()
            .OrderByDescending(p => p.Id)
            .Select(p => new SaleLine(p.ProductId, p.ProductName, p.Quantity, p.AmountCents, p.UnitCostCents))
            .ToListAsync();
        Dictionary<int, string> names = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name);

        OnlineRevenue = online.Sum(l => l.RevenueCents);
        RecordedRevenue = recorded.Sum(l => l.RevenueCents);
        Products = online.Concat(recorded)
            .GroupBy(l => (l.ProductId, Name: l.ProductId is null ? l.Name : null))
            .Select(group => new ProductMargin(
                group.Key.ProductId is { } id && names.TryGetValue(id, out string? name) ? name : group.First().Name,
                group.Sum(l => l.Quantity),
                group.Sum(l => l.RevenueCents),
                group.Sum(l => (long)(l.UnitCostCents ?? 0) * l.Quantity),
                group.Count(l => l.UnitCostCents is null)))
            .OrderBy(p => p.MissingCosts > 0)
            .ThenByDescending(p => p.MarginCents)
            .ThenBy(p => p.Name)
            .ToList();
    }
}