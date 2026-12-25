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
    LiveCartService liveCart,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    PickupOrders orders,
    CheckoutHolds holds,
    StripePaymentIntents stripe,
    SiteCopyReader siteCopyReader,
    ILogger<CartModel> logger) : PageModel
{
    public CartSummary Summary { get; private set; } = new([], []);
    public List<PickupDaySnapshot> UpcomingPickups { get; private set; } = [];
    public PickupDaySnapshot? SelectedPickupDay { get; private set; }
    public bool OrdersPaused { get; private set; }
    public string? OrdersPausedMessage { get; private set; }
    public string? PickupInstructions { get; private set; }

    /// <summary>What changed by itself since they last looked.</summary>
    public string? Notice { get; private set; }

    private bool cartChanged;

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
        // No date chosen: use the date the cart is already for, or the next open one.
        pickupDate ??= (await liveCart.GetAsync()).EffectivePickupDate;
        if (pickupDate is null)
        {
            TempData.Error("No pickup date is open right now. You can request flavors for the next order instead.");
        }
        else if (pickupDate is { } targetDate)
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

        DateOnly? requestedDate = PickupDate;
        await LoadAsync();
        if (cartChanged || (requestedDate is not null && PickupDate is not null && requestedDate != PickupDate))
        {
            // Never quietly charge for a different date or amount than the customer was looking at.
            ModelState.Clear();
            ModelState.AddModelError(
                string.Empty,
                requestedDate is { } wanted && PickupDate is { } offered && wanted != offered
                    ? $"{Format.LongDate(wanted)} is not currently open for orders. Your cart now shows {Format.LongDate(offered)}; please check it before continuing."
                    : "Some rolls sold out or changed while you were shopping. Your cart is updated; please check it before continuing.");
        }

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

        string customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        try
        {
            // Starting checkout again replaces any unfinished one, freeing the rolls it was holding.
            if (await holds.ReleaseForCustomerAsync(customerId) is { } beingPaid)
            {
                return RedirectToPage("/CheckoutResult", new { orderId = beingPaid.Id });
            }

            Order order = await orders.CreateAsync(
                customerId,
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
        LiveCartState state = await liveCart.GetAsync(PickupDate, includeScheduleIfEmpty: true);
        UpcomingPickups = state.UpcomingPickups.Where(d => !d.IsOrderCutoffPassed).ToList();
        SelectedPickupDay = state.SelectedPickupDay;
        PickupDate = state.EffectivePickupDate;
        Summary = state.Summary;
        cartChanged = state.WasPruned;
        Notice = cart.TakeNotice();

        (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();
        PickupInstructions = (await siteCopyReader.GetAsync()).PickupInstructions;
    }
}
