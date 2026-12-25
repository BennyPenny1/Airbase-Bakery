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
    ILogger<CartModel> logger) : PageModel
{
    /// <summary>One section per pickup date. Each is its own order.</summary>
    public LiveCart Cart { get; private set; } = LiveCart.Empty;
    public bool OrdersPaused { get; private set; }
    public string? OrdersPausedMessage { get; private set; }

    /// <summary>What changed by itself since they last looked.</summary>
    public string? Notice { get; private set; }

    /// <summary>Rolls that went to another date since then. site.js moves the typed note and code along.</summary>
    public IReadOnlyList<string> Moves { get; private set; } = [];

    /// <summary>The section being checked out.</summary>
    [BindProperty]
    public DateOnly? PickupDate { get; set; }

    [BindProperty]
    [StringLength(40, ErrorMessage = "Promo code must be 40 characters or fewer.")]
    public string? PromoCode { get; set; }

    [BindProperty]
    [StringLength(500, ErrorMessage = "Order notes must be 500 characters or fewer.")]
    public string? CustomerNotes { get; set; }

    /// <summary>What the promo code they tried takes off <see cref="PickupDate"/>'s order.</summary>
    public long DiscountCents { get; private set; }

    public string? PromoProblem { get; private set; }

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostAddAsync(
        int productId,
        int quantity = 1,
        DateOnly? pickupDate = null,
        string? returnUrl = null)
    {
        LiveCart current = await liveCart.GetAsync();

        // No date chosen: use the first date in the cart, or the next open one.
        pickupDate ??= current.Pickups.FirstOrDefault()?.Date
                       ?? (await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false)).FirstOrDefault(d => d.IsOrderable)?.PickupDay.Date;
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
                int currentInCart = cart.Read(targetDate).GetValueOrDefault(productId);
                int clampedAdd = Math.Clamp(quantity, 1, CartLimits.MaxQuantityPerProduct);
                int wantedTotal = Math.Max(currentInCart + clampedAdd, item.Product.MinimumQuantity);
                int desiredTotal = Math.Min(wantedTotal, item.MaxOrderableQuantity);
                if (desiredTotal <= currentInCart)
                {
                    TempData.Error($"You already have all the {item.Product.Name} you can order for {Format.Date(targetDate)}.");
                }
                else
                {
                    cart.Set(targetDate, productId, desiredTotal);
                    TempData.Success(desiredTotal < wantedTotal
                        ? $"Your cart has {desiredTotal} × {item.Product.Name}, the most you can order for {Format.Date(targetDate)}."
                        : $"Added {desiredTotal - currentInCart} × {item.Product.Name} for pickup on {Format.Date(targetDate)}.");
                }
            }
        }

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage();
    }

    public IActionResult OnPostUpdate(DateOnly pickupDate, int productId, int quantity)
    {
        // Only what is already there: rolls are added through Add, which checks they can be ordered.
        if (cart.Read(pickupDate).ContainsKey(productId))
        {
            cart.Set(pickupDate, productId, Math.Clamp(quantity, 0, CartLimits.MaxQuantityPerProduct));
        }

        return RedirectToPage();
    }

    public IActionResult OnPostRemove(DateOnly pickupDate, int productId)
    {
        cart.Set(pickupDate, productId, 0);
        TempData.Success("Item removed from your cart.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostChangeDateAsync(DateOnly pickupDate, DateOnly newDate)
    {
        LiveCart current = await liveCart.GetAsync();
        CartPickup? moving = current.Pickups.FirstOrDefault(p => p.Date == pickupDate);
        if (moving is not null && ChoicesFor(moving, current).Any(d => d.PickupDay.Date == newDate))
        {
            cart.Move(pickupDate, newDate, cart.Read(pickupDate));
        }
        else
        {
            TempData.Error($"Those rolls can't all move to {Format.Date(newDate)}, so the date wasn't changed.");
        }

        return RedirectToPage();
    }

    /// <summary>Shows what a promo code takes off before anything is ordered. It is checked again at checkout.</summary>
    public async Task<IActionResult> OnPostPromoAsync()
    {
        await LoadAsync();
        CartPickup? pickup = Cart.Pickups.FirstOrDefault(p => p.Date == PickupDate);
        if (pickup is null)
        {
            return Page(); // The rolls moved to another date. The note about it is only shown once, so don't lose it.
        }

        if (string.IsNullOrWhiteSpace(PromoCode))
        {
            PromoProblem = "Enter a code first.";
        }
        else if (ModelState.IsValid)
        {
            try
            {
                (_, DiscountCents) = await orders.CheckPromoAsync(
                    User.FindFirstValue(ClaimTypes.NameIdentifier), PromoCode, pickup.Summary.TotalCents);
            }
            catch (ArgumentException ex)
            {
                PromoProblem = ex.Message;
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnPostCheckoutAsync()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return Challenge();
        }

        await LoadAsync();
        CartPickup? pickup = PickupDate is null && Cart.Pickups.Count == 1
            ? Cart.Pickups[0]
            : Cart.Pickups.FirstOrDefault(p => p.Date == PickupDate);
        // Never quietly charge for a different date or amount than the customer was looking at.
        // A note they haven't seen yet means the cart changed after this page was opened.
        if (Cart.Changed || Notice is not null)
        {
            ModelState.Clear();
            ModelState.AddModelError(string.Empty, "Your cart changed while you were shopping. Please check it before continuing.");
        }
        else if (Cart.Pickups.Count == 0)
        {
            ModelState.AddModelError(string.Empty, "Your cart is empty.");
        }
        else if (pickup is null)
        {
            ModelState.AddModelError(string.Empty, PickupDate is { } wanted
                ? $"{Format.LongDate(wanted)} is not currently open for orders. Please check your cart before continuing."
                : "Choose which pickup date to check out.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        string customerId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        PickupDate = pickup!.Date;
        if (!string.IsNullOrWhiteSpace(PromoCode))
        {
            try
            {
                await orders.CheckPromoAsync(customerId, PromoCode, pickup.Summary.TotalCents);
            }
            catch (ArgumentException ex)
            {
                PromoProblem = ex.Message; // shown at the box, with nothing ordered yet
                return Page();
            }
        }

        Order? order = null;
        try
        {
            // Starting checkout again replaces any unfinished one, freeing the rolls it was holding.
            if (await holds.ReleaseForCustomerAsync(customerId) is { } beingPaid)
            {
                return RedirectToPage("/CheckoutResult", new { orderId = beingPaid.Id });
            }

            order = await orders.CreateAsync(
                customerId,
                pickup!.Date,
                pickup.Summary.Lines.ToDictionary(x => x.ProductId, x => x.Quantity),
                CustomerNotes,
                PromoCode);
            Stripe.PaymentIntent paymentIntent = await stripe.CreateAsync(order);
            await orders.AttachPaymentIntentAsync(order, paymentIntent.Id);
            cart.CheckedOutAs(pickup.Date, order.Id);
            return RedirectToPage("/Checkout", new { orderId = order.Id, });
        }
        catch (ArgumentException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not create a payment intent for pickup checkout");
            if (order is not null)
            {
                // Payment never started, so don't leave an unpaid order behind that holds the rolls.
                await holds.ReleaseForCustomerAsync(customerId);
            }

            ModelState.AddModelError(
                string.Empty,
                "Checkout is temporarily unavailable. Please try again later, or contact me to place your order.");
        }

        return Page();
    }

    /// <summary>The dates these rolls can move to without losing any or mixing with another order, and the date they are for now.</summary>
    public static List<PickupDaySnapshot> ChoicesFor(CartPickup pickup, LiveCart cart) =>
        cart.Upcoming
            .Where(d => d.PickupDay.Date == pickup.Date ||
                        (cart.Pickups.All(p => p.Date != d.PickupDay.Date) && HasEverything(d, pickup.Summary)))
            .ToList();

    private async Task LoadAsync()
    {
        Cart = await liveCart.GetAsync();
        Notice = cart.TakeNotice();
        Moves = cart.TakeMoves();
        (OrdersPaused, OrdersPausedMessage) = await calendar.GetOrderPauseAsync();
    }

    private static bool HasEverything(PickupDaySnapshot day, CartSummary cart) =>
        day.IsOrderable &&
        (day.TotalRemaining ?? int.MaxValue) >= cart.ItemCount &&
        cart.Lines.All(line => day.Items.Any(i => i.Product.Id == line.ProductId && i.MaxOrderableQuantity >= line.Quantity));
}
