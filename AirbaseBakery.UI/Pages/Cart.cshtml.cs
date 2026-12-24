using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

/// <summary>Cart review and order creation. Guests can build a cart; checkout requires an account.</summary>
public class CartModel(
    CartCookie cart,
    CartPricing pricing,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    PickupOrders orders,
    StripePaymentIntents stripe,
    StoreDbContext db,
    SiteCopyReader siteCopyReader,
    ILogger<CartModel> logger) : PageModel
{
    public CartSummary Summary { get; private set; } = new([], []);
    public bool UsesScheduledPickups { get; private set; }
    public List<PickupDaySnapshot> UpcomingPickups { get; private set; } = [];
    public PickupDaySnapshot? SelectedPickupDay { get; private set; }
    public DateOnly EarliestPickup { get; private set; }
    public List<DateOnly> BlockedDates { get; private set; } = [];
    public int NoticeDays { get; private set; }
    public bool OrdersPaused { get; private set; }
    public string? OrdersPausedMessage { get; private set; }
    public string? PickupInstructions { get; private set; }

    [BindProperty]
    public DateOnly? PickupDate { get; set; }

    [BindProperty]
    [StringLength(40, ErrorMessage = "Promo code must be 40 characters or fewer.")]
    public string? PromoCode { get; set; }

    [BindProperty]
    [StringLength(500, ErrorMessage = "Order notes must be 500 characters or fewer.")]
    public string? CustomerNotes { get; set; }

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostAddAsync(
        int productId,
        int quantity = 1,
        DateOnly? pickupDate = null,
        string? returnUrl = null)
    {
        bool usesScheduled = await schedule.UsesScheduledPickupDaysAsync();
        if (usesScheduled && pickupDate is { } targetDate)
        {
            PickupDaySnapshot? day = await schedule.GetPickupDayAsync(targetDate, includeUnpublished: false);
            PickupDayItemSnapshot? item = day?.Items.FirstOrDefault(i => i.Product.Id == productId);
            if (day is null || item is null || !day.IsOrderable || item.IsSoldOut)
            {
                TempData.Error("Sorry, that bake is no longer available for the selected pickup date.");
            }
            else
            {
                int currentInCart = cart.PickupDate == targetDate ? cart.Read().GetValueOrDefault(productId) : 0;
                int clampedAdd = Math.Clamp(quantity, 1, CartLimits.MaxQuantityPerProduct);
                int desiredTotal = Math.Min(currentInCart + clampedAdd, item.MaxOrderableQuantity);
                if (desiredTotal <= 0)
                {
                    TempData.Error($"{item.Product.Name} is sold out for {Format.Date(targetDate)}.");
                }
                else
                {
                    if (cart.PickupDate != targetDate)
                    {
                        cart.Add(productId, desiredTotal, targetDate);
                    }
                    else
                    {
                        cart.Set(productId, desiredTotal);
                        cart.SetPickupDate(targetDate);
                    }

                    TempData.Success($"Added {item.Product.Name} for {Format.Date(targetDate)} pickup.");
                }
            }

            return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage();
        }

        Product? product = await db.Products.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == productId && p.IsAvailable && p.PriceCents > 0);
        if (product is null)
        {
            TempData.Error("Sorry, that item is no longer available.");
        }
        else
        {
            cart.Add(productId, Math.Clamp(quantity, 1, CartLimits.MaxQuantityPerProduct), pickupDate);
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

    public IActionResult OnPostChangeDate(DateOnly pickupDate)
    {
        cart.SetPickupDate(pickupDate);
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCheckoutAsync()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return Challenge();
        }

        await LoadAsync();
        if (Summary.IsEmpty)
        {
            ModelState.AddModelError(string.Empty, "Your cart is empty.");
        }

        DateOnly? chosenDate = PickupDate ?? cart.PickupDate;
        if (chosenDate is null)
        {
            ModelState.AddModelError(nameof(PickupDate), "Choose a pickup date.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        try
        {
            Order order = await orders.CreateAsync(
                User.FindFirstValue(ClaimTypes.NameIdentifier)!,
                chosenDate!.Value,
                Summary.Lines.ToDictionary(x => x.ProductId, x => x.Quantity),
                CustomerNotes,
                PromoCode);
            Stripe.PaymentIntent paymentIntent = await stripe.CreateAsync(order);
            await orders.AttachPaymentIntentAsync(order, paymentIntent.Id);
            return RedirectToPage("/Checkout", new { orderId = order.Id, });
        }
        catch (ArgumentException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not create a payment intent for pickup checkout");
            ModelState.AddModelError(
                string.Empty,
                "Checkout is temporarily unavailable. Please try again later, or contact me to place your order.");
        }

        return Page();
    }

    private async Task LoadAsync()
    {
        UsesScheduledPickups = await schedule.UsesScheduledPickupDaysAsync();
        if (UsesScheduledPickups)
        {
            UpcomingPickups = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false);
            DateOnly? effectiveDate = PickupDate ?? cart.PickupDate;
            if (effectiveDate is null || UpcomingPickups.All(d => d.PickupDay.Date != effectiveDate.Value))
            {
                SelectedPickupDay = UpcomingPickups.FirstOrDefault(d => d.IsOrderable) ?? UpcomingPickups.FirstOrDefault();
                effectiveDate = SelectedPickupDay?.PickupDay.Date;
            }
            else
            {
                SelectedPickupDay = UpcomingPickups.FirstOrDefault(d => d.PickupDay.Date == effectiveDate.Value);
            }

            PickupDate = effectiveDate;
            Summary = await pricing.PriceAsync(cart.Read(), effectiveDate);
        }
        else
        {
            Summary = await pricing.PriceAsync(cart.Read());
        }

        var ids = Summary.Lines.Select(x => x.ProductId).ToList();
        NoticeDays = await calendar.GetNoticeDaysAsync(ids);
        EarliestPickup = await calendar.EarliestPickupAsync(ids);
        List<DateOnly> blocked = await calendar.UpcomingBlockedDatesAsync();
        List<DateOnly> full = await calendar.UpcomingFullDatesAsync();
        BlockedDates = blocked.Union(full).OrderBy(d => d).ToList();
        (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();
        PickupInstructions = (await siteCopyReader.GetAsync()).PickupInstructions;
    }
}
