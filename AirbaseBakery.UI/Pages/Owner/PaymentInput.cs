using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AirbaseBakery.UI.Pages.Owner;

/// <summary>"Record a payment" form: a sale taken outside the shop (Venmo, cash, ...).</summary>
public class PaymentInput
{
    [Required(ErrorMessage = "Enter the amount received.")]
    [Range(typeof(decimal), "0.01", "100000", ErrorMessage = "Enter an amount between $0.01 and $100,000.")]
    [Display(Name = "Amount (USD)")]
    public decimal? Amount { get; set; }

    [Required(ErrorMessage = "Choose the date it was paid.")]
    [Display(Name = "Date paid")]
    public DateOnly? Date { get; set; }

    /// <summary>The bake ordered; null means "Other / custom order" (describe it in <see cref="Note"/>).</summary>
    [Display(Name = "What they ordered")]
    public int? ProductId { get; set; }

    [Required(ErrorMessage = "Enter how many.")]
    [Range(1, 10000, ErrorMessage = "Enter a quantity between 1 and 10,000.")]
    [Display(Name = "How many")]
    public int? Quantity { get; set; } = 1;

    /// <summary>Choices for the bake dropdown (every bake, shown or hidden). Filled by the page, never bound.</summary>
    [BindNever]
    public List<(int Id, string Name)> ProductChoices { get; set; } = [];

    [StringLength(200)]
    [Display(Name = "Customer")]
    public string? Customer { get; set; }

    [StringLength(500)]
    [Display(Name = "Note")]
    public string? Note { get; set; }
}