using System.Security.Claims;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

/// <summary>Cart review, pickup date selection and hand-off to Stripe Checkout. Guests can build a cart; checkout requires an account.</summary>
public class CartModel(CartCookie cart, CartPricing pricing, StoreCalendar calendar, PickupOrders orders, StripeCheckout stripe, StoreDbContext db, ILogger<CartModel> logger) : PageModel
{
    public CartSummary Summary { get; private set; } = new([], []);
    public DateOnly EarliestPickup { get; private set; }
    public List<DateOnly> BlockedDates { get; private set; } = [];
    public int NoticeDays { get; private set; }
    [BindProperty] public DateOnly? PickupDate { get; set; }

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostAddAsync(int productId, int quantity = 1, string? returnUrl = null)
    {
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId && p.IsAvailable && p.PriceCents > 0);
        if (product is null)
            TempData.Error("Sorry, that item is no longer available.");
        else
        {
            cart.Add(productId, Math.Clamp(quantity, 1, CartLimits.MaxQuantityPerProduct));
            TempData.Success($"Added {product.Name} to your cart.");
        }
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage();
    }

    public IActionResult OnPostUpdate(int productId, int quantity)
    {
        cart.Set(productId, Math.Clamp(quantity, 0, CartLimits.MaxQuantityPerProduct));
        return RedirectToPage();
    }

    public IActionResult OnPostRemove(int productId)
    {
        cart.Remove(productId);
        TempData.Success("Item removed from your cart.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCheckoutAsync()
    {
        if (User.Identity?.IsAuthenticated != true) return Challenge();
        await LoadAsync();
        if (Summary.IsEmpty) ModelState.AddModelError("", "Your cart is empty.");
        if (PickupDate is null) ModelState.AddModelError(nameof(PickupDate), "Choose a pickup date.");
        if (!ModelState.IsValid) return Page();
        try
        {
            var order = await orders.CreateAsync(User.FindFirstValue(ClaimTypes.NameIdentifier)!, PickupDate!.Value,
                Summary.Lines.ToDictionary(x => x.ProductId, x => x.Quantity));
            var session = await stripe.CreateAsync(order);
            await orders.AttachCheckoutSessionAsync(order, session.Id);
            return Redirect(session.Url);
        }
        catch (ArgumentException ex) { ModelState.AddModelError("", ex.Message); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not create checkout session");
            ModelState.AddModelError("", "Checkout is temporarily unavailable. Please try again later, or contact me to place your order.");
        }
        return Page();
    }

    private async Task LoadAsync()
    {
        Summary = await pricing.PriceAsync(cart.Read());
        NoticeDays = await calendar.GetNoticeDaysAsync();
        EarliestPickup = await calendar.EarliestPickupAsync();
        BlockedDates = await calendar.UpcomingBlockedDatesAsync();
    }
}
