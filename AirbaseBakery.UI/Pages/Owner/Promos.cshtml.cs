using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages.Owner;

public class PromosModel(StoreDbContext db, TimeProvider clock) : PageModel
{
    public List<PromoCode> Promos { get; private set; } = [];

    [BindProperty]
    public PromoInput Input { get; set; } = new();

    public class PromoInput
    {
        [Required(ErrorMessage = "Enter a promo code.")]
        [StringLength(40, ErrorMessage = "Code must be 40 characters or fewer.")]
        [RegularExpression(@"^[A-Za-z0-9_-]+$", ErrorMessage = "Use only letters, numbers, hyphens, or underscores.")]
        public string Code { get; set; } = string.Empty;

        [StringLength(200)]
        public string? Description { get; set; }

        [Required]
        public string DiscountType { get; set; } = "percent";

        [Required(ErrorMessage = "Enter a discount value.")]
        [Range(0.01, 10000, ErrorMessage = "Enter a positive discount value.")]
        public decimal? Value { get; set; }

        public DateOnly? ExpiresOn { get; set; }

        [Range(1, 100000, ErrorMessage = "Max uses must be at least 1.")]
        public int? MaxUses { get; set; }
    }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        string normalized = (Input.Code ?? string.Empty).Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(normalized) &&
            await db.PromoCodes.AnyAsync(x => x.Code == normalized))
        {
            ModelState.AddModelError("Input.Code", $"Promo code '{normalized}' already exists.");
        }

        if (Input.DiscountType == "percent" && Input.Value is > 100)
        {
            ModelState.AddModelError("Input.Value", "Percentage discount must be between 1 and 100.");
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync();
            return Page();
        }

        var promo = new PromoCode
        {
            Code = normalized,
            Description = string.IsNullOrWhiteSpace(Input.Description) ? null : Input.Description.Trim(),
            PercentOff = Input.DiscountType == "percent"
                ? (int)Math.Round(Input.Value!.Value, MidpointRounding.AwayFromZero)
                : null,
            AmountOffCents = Input.DiscountType == "amount"
                ? (int)Math.Round(Input.Value!.Value * 100m, MidpointRounding.AwayFromZero)
                : null,
            ExpiresOn = Input.ExpiresOn,
            MaxUses = Input.MaxUses,
            IsActive = true,
            CreatedAt = clock.GetUtcNow()
        };

        db.PromoCodes.Add(promo);
        await db.SaveChangesAsync();
        TempData.Success($"Promo code {promo.Code} created.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostToggleAsync(int id)
    {
        PromoCode? promo = await db.PromoCodes.FindAsync(id);
        if (promo is null)
        {
            return NotFound();
        }

        promo.IsActive = !promo.IsActive;
        await db.SaveChangesAsync();
        TempData.Success(promo.IsActive
            ? $"Promo code {promo.Code} is now active."
            : $"Promo code {promo.Code} is now paused.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        PromoCode? promo = await db.PromoCodes.FindAsync(id);
        if (promo is null)
        {
            return NotFound();
        }

        db.PromoCodes.Remove(promo);
        await db.SaveChangesAsync();
        TempData.Success($"Promo code {promo.Code} deleted.");
        return RedirectToPage();
    }

    private async Task LoadAsync() =>
        Promos = await db.PromoCodes.AsNoTracking()
            .OrderByDescending(x => x.IsActive)
            .ThenByDescending(x => x.Id)
            .ToListAsync();
}
