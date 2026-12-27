using System.ComponentModel.DataAnnotations;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Mvc;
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
    Loyalty loyalty,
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

    /// <summary>Asked only of someone who isn't signed in.</summary>
    [BindProperty]
    public string? GuestName { get; set; }

    [BindProperty]
    public string? GuestEmail { get; set; }

    /// <summary>The total on the page when they pressed checkout, so nobody pays more than they saw.</summary>
    [BindProperty]
    public long? SeenTotalCents { get; set; }

    /// <summary>The offer on each date's order and what it takes off, or why the typed code doesn't work.</summary>
    public Dictionary<DateOnly, AppliedPromo> Promos { get; } = [];

    public LoyaltyProgram Club { get; private set; } = new();
    public LoyaltyBalance Points { get; private set; } = LoyaltyBalance.None;

    /// <summary>Rewards they have and can use on one of these orders.</summary>
    public List<PromoCode> MyRewards { get; private set; } = [];

    /// <summary>Rewards they have the points for.</summary>
    public List<LoyaltyReward> CanGet { get; private set; } = [];
    public bool SignedIn => guest.AccountId is not null;

    /// <param name="Code">What they typed, or null when they typed nothing.</param>
    /// <param name="AddProductId">The free bake to put in the cart to get the offer, when this date has it.</param>
    public sealed record AppliedPromo(
        string? Code, long DiscountCents, string? Problem = null, string? Label = null, string? Gift = null, string? Hint = null, int? AddProductId = null, string? OnlyFor = null);

    public long TotalFor(CartPickup pickup) => pickup.Summary.TotalCents - (Promos.GetValueOrDefault(pickup.Date)?.DiscountCents ?? 0);

    private const string ProblemKey = "cart-promo-problem";

    public async Task OnGetAsync()
    {
        await LoadAsync();
        if (TempData[ProblemKey] is string[] { Length: 3 } said)
        {
            foreach (DateOnly date in Promos.Keys.Where(d => Format.Iso(d) == said[0]).ToList())
            {
                Promos[date] = Promos[date] with { Problem = said[1], Code = said[2].Length > 0 ? said[2] : Promos[date].Code };
            }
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
            TempData.Error("No pickup date is open right now. You can request a custom bake instead.");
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
                int wantedTotal = CartLimits.RoundUp(Math.Max(currentInCart + clampedAdd, item.Product.MinimumQuantity), item.Product.QuantityStep);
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
    public async Task<IActionResult> OnPostPromoAsync()
    {
        await LoadAsync();
        CartPickup? pickup = Cart.Pickups.FirstOrDefault(p => p.Date == PickupDate);
        if (pickup is null)
        {
            return ShowCart(); // The rolls moved to another date.
        }

        if (string.IsNullOrWhiteSpace(PromoCode))
        {
            bool had = cart.PromoFor(pickup.Date) is not null;
            cart.SetPromo(pickup.Date, null);
            Promos[pickup.Date] = new AppliedPromo(null, 0, had ? null : "Enter a code first.");
        }
        else if (ModelState.IsValid)
        {
            await ApplyPromoAsync(pickup, PromoCode);
            KeepOnOneDate(pickup.Date);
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

        if (date is { } asked && Promos.GetValueOrDefault(asked) is { Problem: { } problem } promo)
        {
            TempData[ProblemKey] = new[] { Format.Iso(asked), problem, promo.Code ?? string.Empty };
        }

        return RedirectToPage();
    }

    /// <summary>A reward works once, so using it for one date takes it off the others.</summary>
    private void KeepOnOneDate(DateOnly date)
    {
        if (cart.PromoFor(date) is { } code && MyRewards.Any(r => r.Code == code))
        {
            foreach (DateOnly other in cart.Dates.Where(d => d != date && cart.PromoFor(d) == code).ToList())
            {
                cart.SetPromo(other, null);
            }
        }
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
        if (string.IsNullOrWhiteSpace(PromoCode))
        {
            cart.SetPromo(pickup.Date, null);
            Promos[pickup.Date] = new AppliedPromo(null, 0);
        }
        else if (!await ApplyPromoAsync(pickup, PromoCode, details?.Email) || Promos[pickup.Date] is { DiscountCents: 0, Gift: null })
        {
            return Page(); // The reason is shown at the box, with nothing ordered yet.
        }

        if (TotalFor(pickup) > SeenTotalCents)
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
                itemNotes: ItemNotes.Select(n => (n.ProductId, new ItemNote(n.Quantity ?? 0, n.Text ?? string.Empty))).ToList());
            if (order.TotalCents == 0)
            {
                await payments.ConfirmFreeAsync(order.Id);
                cart.CheckedOutAs(pickup.Date, order.Id);
                return RedirectToPage("/CheckoutResult", new { orderId = order.Id });
            }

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
        await LoadRewardsAsync();
        if (guest.CustomerId is { } customer)
        {
            List<DateOnly> dates = Cart.Pickups.Select(p => p.Date).ToList();
            List<Order> paid = await db.Orders.AsNoTracking().Include(o => o.Items)
                .Where(o => o.CustomerId == customer && dates.Contains(o.PickupDate) && !o.IsCustomOrder &&
                            o.PaymentStatus == PaymentStatuses.Paid && FulfillmentStatuses.Open.Contains(o.FulfillmentStatus))
                .ToListAsync();
            foreach (List<Order> together in Handover.Group(paid))
            {
                Already[together[0].PickupDate] = Handover.Merge(together);
            }
        }

        foreach (CartPickup pickup in Cart.Pickups)
        {
            if (cart.PromoFor(pickup.Date) is { } code)
            {
                await ApplyPromoAsync(pickup, code);
            }
            else
            {
                Promos[pickup.Date] = new AppliedPromo(null, 0);
            }
        }
    }

    /// <summary>Gets a reward for points and puts it on this order in one go.</summary>
    public async Task<IActionResult> OnPostRewardAsync(int rewardId)
    {
        await LoadAsync();
        if (guest.AccountId is not { } account)
        {
            return Challenge();
        }

        if (Cart.Pickups.FirstOrDefault(p => p.Date == PickupDate) is not { } pickup || CanGet.FirstOrDefault(r => r.Id == rewardId) is not { } reward)
        {
            return ShowCart();
        }

        // Looked at first, so nobody spends points on something that does nothing for this cart.
        var trial = new PromoCode();
        trial.CopyOffer(reward);
        PromoOffer offer = Promotions.Price(trial, pickup.Summary);
        // Nor on two free rolls when the cart has one.
        string? problem = !offer.Applies || reward.Kind == PromoKinds.FreeBake && offer.Hint is not null ? offer.Hint : null;
        try
        {
            if (problem is null)
            {
                await ApplyPromoAsync(pickup, (await loyalty.ClaimAsync(account, rewardId)).Code);
                await LoadRewardsAsync();
                KeepOnOneDate(pickup.Date);
            }
        }
        catch (ArgumentException ex)
        {
            problem = ex.Message;
        }

        if (problem is not null)
        {
            Promos[pickup.Date] = Promos[pickup.Date] with { Problem = problem };
        }

        return ShowCart(pickup.Date);
    }

    private async Task LoadRewardsAsync()
    {
        Club = await loyalty.ProgramAsync();
        if (guest.AccountId is not { } account || Cart.Pickups.Count == 0 || OrdersPaused)
        {
            return; // Nothing can be ordered, so no points get spent either.
        }

        MyRewards = await loyalty.UnusedAsync(account);
        if (Club.IsOn)
        {
            Points = await loyalty.BalanceAsync(account);
            List<LoyaltyReward> rewards = await loyalty.RewardsAsync();
            HashSet<int> usedUp = await loyalty.UsedUpAsync(account, rewards);
            CanGet = rewards.Where(r => r.Points <= Points.Ready && !usedUp.Contains(r.Id) && MyRewards.All(m => m.RewardId != r.Id)).ToList();
        }
    }

    /// <summary>Works out the discount again each time, because the amount, the code or who is signed in may have changed.</summary>
    private async Task<bool> ApplyPromoAsync(CartPickup pickup, string typed, string? email = null)
    {
        string code = typed.Trim().ToUpperInvariant();
        try
        {
            await ShowAsync(pickup, await new Promotions(db, calendar).CheckCodeAsync(guest.CustomerId, email, code, pickup.Summary), code);
            cart.SetPromo(pickup.Date, code); // Also when it takes nothing off yet, so it works once they add what's missing.
            return true;
        }
        catch (ArgumentException ex)
        {
            cart.SetPromo(pickup.Date, null);
            Promos[pickup.Date] = new AppliedPromo(code, 0, ex.Message);
            return false;
        }
    }

    private async Task ShowAsync(CartPickup pickup, PromoOffer offer, string code)
    {
        int? gift = offer.Applies || pickup.Summary.Lines.Any(l => l.ProductId == offer.Promo.GiftProductId) ? null : offer.Promo.GiftProductId;
        Product? toAdd = pickup.Day.Items.FirstOrDefault(i => i.Product.Id == gift && i.MaxOrderableQuantity > 0 && !i.IsSoldOut)?.Product;
        bool canAdd = toAdd is not null;
        string? hint = gift is not null && !canAdd
            ? $"{offer.Promo.GiftName} isn't available for this pickup date."
            : toAdd?.MinimumQuantity > 1 && offer.Hint is not null ? $"{offer.Hint} The smallest order is {toAdd.MinimumQuantity}, so you pay for {toAdd.MinimumQuantity - 1}."
            : offer.Hint;
        Promos[pickup.Date] = new AppliedPromo(
            code, offer.DiscountCents, null, PickupOrders.NameOnOrder(offer.Promo) ?? $"Promo ({offer.Promo.Code})", offer.Gift, hint, canAdd ? gift : null,
            offer.Promo.OnlyFor(await db.Products.AsNoTracking().Where(p => offer.Promo.BakeIds.Contains(p.Id)).ToListAsync()));
    }

    private static bool HasEverything(PickupDaySnapshot day, CartSummary cart) =>
        day.IsOrderable &&
        (day.TotalRemaining ?? int.MaxValue) >= cart.ItemCount &&
        cart.Lines.All(line => day.Items.Any(i => i.Product.Id == line.ProductId && i.MaxOrderableQuantity >= line.Quantity));
}
