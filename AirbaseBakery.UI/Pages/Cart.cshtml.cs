using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Pages;

/// <summary>Cart review and order creation. Guests can build a cart; and check out with just a name and email.</summary>
public class CartModel(
    CartCookie cart,
    LiveCartService liveCart,
    StoreCalendar calendar,
    PickupScheduleService schedule,
    PickupOrders orders,
    StripeWebhook payments,
    CartOffers offers,
    CheckoutHolds holds,
    StripePaymentIntents stripe,
    StoreDbContext db,
    GuestCustomer guest,
    ILogger<CartModel> logger) : PageModel
{
    /// <summary>One section per pickup date. Each is its own order.</summary>
    public LiveCart Cart { get; private set; } = LiveCart.Empty;
    public DateOnly Today => calendar.Today;
    public bool OrdersPaused { get; private set; }
    public string? OrdersPausedMessage { get; private set; }

    /// <summary>What they already ordered and paid for, by pickup date. This cart is added to it.</summary>
    public Dictionary<DateOnly, Order> Already { get; } = [];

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

    /// <summary>They asked to replace the offer this date already has. Never assumed, because it costs what the old one took off.</summary>
    [BindProperty]
    public bool SwitchOffer { get; set; }

    [BindProperty]
    [StringLength(500, ErrorMessage = "Order notes must be 500 characters or fewer.")]
    public string? CustomerNotes { get; set; }

    /// <summary>Notes on single bakes, in the order they are on the page.</summary>
    [BindProperty]
    public List<ItemNoteInput> ItemNotes { get; set; } = [];

    public sealed class ItemNoteInput
    {
        public int ProductId { get; set; }

        /// <summary>How many it is for. Null for all of them.</summary>
        public int? Quantity { get; set; }

        [StringLength(ItemNote.MaxLength, ErrorMessage = "A note on a bake must be 200 characters or fewer.")]
        public string? Text { get; set; }
    }

    /// <summary>They started paying for something in this cart, and the hold ran out before they finished.</summary>
    public bool CheckoutTimedOut { get; private set; }

    /// <summary>Asked only of someone who isn't signed in.</summary>
    [BindProperty]
    public string? GuestName { get; set; }

    [BindProperty]
    public string? GuestEmail { get; set; }

    /// <summary>The total on the page when they pressed checkout, so nobody pays more than they saw.</summary>
    [BindProperty]
    public long? SeenTotalCents { get; set; }

    public CartOffers Offers => offers;

    public bool SignedIn => guest.AccountId is not null;

    /// <summary>With several dates, the one that is open: the last one they did something with, or the first.</summary>
    public DateOnly? OpenDate => Cart.Pickups.FirstOrDefault(p => p.Date == PickupDate)?.Date
                                 ?? Cart.Pickups.FirstOrDefault(p => p.Date.DayNumber == lastOpen)?.Date
                                 ?? Cart.Pickups.FirstOrDefault()?.Date;

    private int? lastOpen; // a day number, because TempData reads a date in a string back as something else
    private const string OpenKey = "cart-open-date";
    private const string ProblemKey = "cart-promo-problem";

    public override void OnPageHandlerExecuted(PageHandlerExecutedContext context)
    {
        if (context.Result is not (null or PageResult) && PickupDate is { } date)
        {
            TempData[OpenKey] = date.DayNumber;
        }
    }

    public async Task OnGetAsync()
    {
        await LoadAsync();
        lastOpen = TempData[OpenKey] as int?;
        if (TempData[ProblemKey] is string[] { Length: 3 } said)
        {
            offers.Dates.FirstOrDefault(d => Format.Iso(d.Key) == said[0]).Value?.Refuse(said[1], said[2].TrimToNull());
        }
    }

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
            TempData.Error("No pickup date is open right now. You can request a bake instead.");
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
                int wantedTotal = CartLimits.RoundUp(Math.Max(currentInCart + clampedAdd, item.Product.SmallestOrder), item.Product.QuantityStep);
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
                        : $"Added {desiredTotal - currentInCart} × {item.Product.Name} for pickup on {Format.ShortDate(targetDate)}.");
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

    public async Task<IActionResult> OnPostRemoveAsync(DateOnly pickupDate, int productId)
    {
        cart.Set(pickupDate, productId, 0);
        TempData.Success($"{await db.Products.Where(p => p.Id == productId).Select(p => p.Name).FirstOrDefaultAsync() ?? "Item"} removed from your cart.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostChangeDateAsync(DateOnly pickupDate, DateOnly newDate)
    {
        LiveCart current = await liveCart.GetAsync();
        CartPickup? moving = current.Pickups.FirstOrDefault(p => p.Date == pickupDate);
        if (moving is not null && ChoicesFor(moving, current).Any(d => d.PickupDay.Date == newDate))
        {
            cart.Move(pickupDate, newDate, cart.Read(pickupDate));
            PickupDate = newDate;
            TempData.Success($"Moved to {Format.LongDate(newDate)}.");
            return RedirectToPage(null, null, null, $"pickup-{Format.Iso(newDate)}");
        }
        else
        {
            TempData.Error($"Those bakes can't all move to {Format.Date(newDate)}, so the date wasn't changed.");
        }

        return RedirectToPage();
    }

    /// <summary>Shows what a promo code takes off before anything is ordered. It is checked again at checkout.</summary>
    /// <param name="keep">Goes back to the offer the date already has.</param>
    public async Task<IActionResult> OnPostPromoAsync(bool keep = false)
    {
        PromoCode = keep ? null : PromoCode;
        await LoadAsync();
        CartPickup? pickup = Cart.Pickups.FirstOrDefault(p => p.Date == PickupDate);
        if (pickup is null)
        {
            return ShowCart(); // The rolls moved to another date.
        }

        if (string.IsNullOrWhiteSpace(PromoCode))
        {
            offers.TakeOff(pickup, cart.PromoFor(pickup.Date) is null ? "Enter a code first." : null);
        }
        else if (ModelState.IsValid)
        {
            await offers.UseCodeAsync(pickup, PromoCode, switchOffer: SwitchOffer);
            offers.KeepRewardOnOneDate(pickup.Date);
        }
        else
        {
            return Page();
        }

        return ShowCart(pickup.Date);
    }

    /// <summary>
    /// Opens the cart again, so the Back button and a refresh don't ask to send the form once more. The code is in the
    /// cart by now, and why it didn't work goes along.
    /// </summary>
    private IActionResult ShowCart(DateOnly? date = null)
    {
        if (Notice is not null || Moves.Count > 0)
        {
            return Page(); // The note about what changed is only shown once, so don't lose it.
        }

        if (date is { } asked && offers.Dates.GetValueOrDefault(asked) is { Problem: { } problem } offer)
        {
            TempData[ProblemKey] = new[] { Format.Iso(asked), problem, offer.Code ?? string.Empty };
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCheckoutAsync()
    {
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

        GuestDetails? details = guest.AccountId is null && ModelState.IsValid ? ReadGuestDetails() : null;
        if (!ModelState.IsValid)
        {
            return Page();
        }

        string customerId = guest.EnsureId();
        PickupDate = pickup!.Date;
        DateOffer offer = offers.For(pickup);
        if (string.IsNullOrWhiteSpace(PromoCode))
        {
            offers.TakeOff(pickup);
        }
        else if (!await offers.UseCodeAsync(pickup, PromoCode, details?.Email, SwitchOffer) || offer is { DiscountCents: 0, Gift: null })
        {
            if (!SwitchOffer && offer.Earlier is { CanSwitch: true, Taken: { } taken } && offer.Problem == taken)
            {
                // They typed a new code and went straight to checkout, so say what to do with it.
                offer.Problem = "Press Switch to use this code, or clear it to keep the old one.";
            }

            return Page(); // The reason is shown at the box, with nothing ordered yet.
        }

        if (offer.Quote.TotalCents > SeenTotalCents)
        {
            ModelState.Remove(nameof(SeenTotalCents));
            ModelState.AddModelError(string.Empty, "Your total changed, because an offer in your cart has ended or you've used it before. Please check it before continuing.");
            return Page();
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
                PromoCode,
                guest: details,
                itemNotes: ItemNotes.Select(n => (n.ProductId, new ItemNote(n.Quantity ?? 0, n.Text ?? string.Empty))).ToList(),
                switchOffer: SwitchOffer);
            if (order.TotalCents == 0)
            {
                await payments.ConfirmFreeAsync(order.Id);
                cart.CheckedOutAs(pickup.Date, order.Id);
                return RedirectToPage("/CheckoutResult", new { orderId = order.Id });
            }

            Stripe.PaymentIntent paymentIntent = await stripe.CreateAsync(order);
            if (!await orders.AttachPaymentIntentAsync(order, paymentIntent.Id))
            {
                await stripe.TryCancelAsync(order);
                throw new ArgumentException(PickupOrders.AnotherCheckout);
            }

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

    private GuestDetails? ReadGuestDetails()
    {
        string? name = GuestName.TrimToNull();
        string? email = GuestEmail.TrimToNull();
        if (name is null)
        {
            ModelState.AddModelError(nameof(GuestName), "Enter your name.");
        }
        else if (name.Length > 120)
        {
            ModelState.AddModelError(nameof(GuestName), "That name is too long.");
        }

        var address = new FullEmailAttribute();
        if (email is null || !address.IsValid(email))
        {
            ModelState.AddModelError(nameof(GuestEmail), address.ErrorMessage!);
        }
        else if (email.Length > 254)
        {
            ModelState.AddModelError(nameof(GuestEmail), "That email is too long.");
        }

        return ModelState.IsValid ? new GuestDetails(name!, email!) : null;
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
        await offers.LoadAsync(Cart.Pickups, canOrder: !OrdersPaused);
        if (guest.CustomerId is { } customer)
        {
            List<DateOnly> dates = Cart.Pickups.Select(p => p.Date).ToList();
            List<Order> paid = await db.Orders.AsNoTracking().Include(o => o.Items)
                .ToHandOver().Where(o => o.CustomerId == customer && dates.Contains(o.PickupDate) && !o.IsCustomOrder)
                .ToListAsync();
            foreach (List<Order> together in Handover.Group(paid))
            {
                Already[together[0].PickupDate] = Handover.Merge(together);
            }

            // Only their newest try: starting another checkout, for any date, closes the one before.
            var last = await db.Orders.AsNoTracking()
                .Where(o => o.CustomerId == customer && !o.IsCustomOrder)
                .OrderByDescending(o => o.Id)
                .Select(o => new { o.PickupDate, o.PaymentStatus, o.CreatedAt, HadPayment = o.StripePaymentIntentId != null })
                .FirstOrDefaultAsync();
            CheckoutTimedOut = last is { PaymentStatus: PaymentStatuses.Expired, HadPayment: true } &&
                               dates.Contains(last.PickupDate) && last.CreatedAt > DateTimeOffset.UtcNow.AddDays(-1);
        }
    }

    /// <summary>Puts this many of a reward on an order: the ones they have first, then for points. None takes it off.</summary>
    public async Task<IActionResult> OnPostRewardAsync(int rewardId, int count = 1)
    {
        await LoadAsync();
        if (guest.AccountId is not { } account)
        {
            return Challenge();
        }

        if (Cart.Pickups.FirstOrDefault(p => p.Date == PickupDate) is not { } pickup)
        {
            return ShowCart();
        }

        return await offers.UseRewardsAsync(account, pickup, rewardId, count, SwitchOffer) is { } beingPaid
            ? RedirectToPage("/CheckoutResult", new { orderId = beingPaid.Id })
            : ShowCart(pickup.Date);
    }

    private static bool HasEverything(PickupDaySnapshot day, CartSummary cart) =>
        day.IsOrderable &&
        (day.TotalRemaining ?? int.MaxValue) >= cart.ItemCount &&
        cart.Lines.All(line => day.Items.Any(i => i.Product.Id == line.ProductId && i.MaxOrderableQuantity >= line.Quantity));
}
