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

    /// <summary>The offer on each date's order and what it takes off, or why the typed code doesn't work.</summary>
    public Dictionary<DateOnly, AppliedPromo> Promos { get; } = [];

    /// <summary>Everything they already ordered for each date, and what a cheaper bake does to its free one.</summary>
    public Dictionary<DateOnly, DateOrders> Earlier { get; } = [];
    public Dictionary<DateOnly, RewardChange> RewardChanges { get; } = [];

    public LoyaltyProgram Club { get; private set; } = new();
    public LoyaltyBalance Points { get; private set; } = LoyaltyBalance.None;

    /// <summary>Rewards they have and can use on one of these orders.</summary>
    public List<PromoCode> MyRewards { get; private set; } = [];

    private List<LoyaltyReward> rewards = [];
    private Dictionary<int, int> leftToGet = []; // for rewards with a limit per customer

    /// <summary>A reward as one order's row shows it.</summary>
    /// <param name="Have">How many they have already, without the ones on other orders in the cart.</param>
    /// <param name="CanBuy">How many more they have the points for.</param>
    /// <param name="Most">The most this order can use.</param>
    /// <param name="On">How many are on this order now.</param>
    public sealed record RewardRow(LoyaltyReward Reward, int Have, int CanBuy, int Most, int On);

    /// <summary>The rewards they can use on this order.</summary>
    public List<RewardRow> RewardsFor(CartPickup pickup)
    {
        HashSet<string> elsewhere = OnOtherDates(pickup.Date);
        string? code = Promos.GetValueOrDefault(pickup.Date) is { Problem: null } promo ? promo.Code : null;
        var rows = new List<RewardRow>();
        foreach (LoyaltyReward reward in rewards)
        {
            List<PromoCode> mine = MyRewards.Where(m => reward.Matches(m) && !elsewhere.Contains(m.Code)).ToList();
            int have = mine.Sum(reward.CountIn);
            int canBuy = Club.IsOn ? Math.Min(Points.Ready / Math.Max(1, reward.Points), leftToGet.GetValueOrDefault(reward.Id, int.MaxValue)) : 0;
            int most = reward.Stacks ? Math.Max(1, Promotions.MostFree(reward, pickup.Summary, Earlier.GetValueOrDefault(pickup.Date)?.Lines)) : 1;
            most = (int)Math.Min(most, (long)have + canBuy);
            if (most > 0)
            {
                rows.Add(new RewardRow(reward, have, canBuy, most, mine.FirstOrDefault(m => m.Code == code) is { } on ? reward.CountIn(on) : 0));
            }
        }

        return rows;
    }

    /// <summary>Rewards they got before the owner changed what there is. Those still work, one at a time.</summary>
    public IEnumerable<PromoCode> OldRewards => MyRewards.Where(m => !rewards.Any(r => r.Matches(m)));

    private HashSet<string> OnOtherDates(DateOnly date) => cart.Dates.Where(d => d != date).Select(cart.PromoFor).OfType<string>().ToHashSet();
    public bool SignedIn => guest.AccountId is not null;

    /// <param name="Code">What they typed, or null when they typed nothing.</param>
    /// <param name="AddProductId">The free bake to put in the cart to get the offer, when this date has it.</param>
    public sealed record AppliedPromo(
        string? Code, long DiscountCents, string? Problem = null, string? Label = null, string? Gift = null, string? Hint = null, int? AddProductId = null, string? OnlyFor = null, string? Why = null, OfferSwitch? Switch = null);

    public long TotalFor(CartPickup pickup) =>
        pickup.Summary.TotalCents + (Promos.GetValueOrDefault(pickup.Date)?.Switch?.Cents ?? RewardChanges.GetValueOrDefault(pickup.Date)?.Cents ?? 0) - (Promos.GetValueOrDefault(pickup.Date)?.DiscountCents ?? 0);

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
            bool had = cart.PromoFor(pickup.Date) is not null;
            cart.SetPromo(pickup.Date, null);
            Promos[pickup.Date] = new AppliedPromo(null, 0, had ? null : "Enter a code first.");
        }
        else if (ModelState.IsValid)
        {
            await ApplyPromoAsync(pickup, PromoCode, switchOffer: SwitchOffer);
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
        else if (!await ApplyPromoAsync(pickup, PromoCode, details?.Email, SwitchOffer) || Promos[pickup.Date] is { DiscountCents: 0, Gift: null })
        {
            if (!SwitchOffer && Earlier[pickup.Date] is { CanSwitch: true, Taken: { } taken } && Promos[pickup.Date] is { } refused && refused.Problem == taken)
            {
                // They typed a new code and went straight to checkout, so say what to do with it.
                Promos[pickup.Date] = refused with { Problem = "Press Switch to use this code, or clear it to keep the old one." };
            }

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
                itemNotes: ItemNotes.Select(n => (n.ProductId, new ItemNote(n.Quantity ?? 0, n.Text ?? string.Empty))).ToList(),
                switchOffer: SwitchOffer);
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

            // Only the newest try for each date: a checkout they started again isn't news.
            var tries = await db.Orders.AsNoTracking()
                .Where(o => o.CustomerId == customer && dates.Contains(o.PickupDate) && !o.IsCustomOrder)
                .Select(o => new { o.Id, o.PickupDate, o.PaymentStatus, o.CreatedAt, HadPayment = o.StripePaymentIntentId != null })
                .ToListAsync();
            CheckoutTimedOut = tries.GroupBy(o => o.PickupDate).Select(g => g.MaxBy(o => o.Id)!)
                .Any(o => o.PaymentStatus == PaymentStatuses.Expired && o.HadPayment && o.CreatedAt > DateTimeOffset.UtcNow.AddDays(-1));
        }

        var promotions = new Promotions(db, calendar);
        foreach (CartPickup pickup in Cart.Pickups)
        {
            DateOrders earlier = Earlier[pickup.Date] = await promotions.OnDateAsync(guest.CustomerId, pickup.Date);
            if (await promotions.RewardChangeAsync(earlier, pickup.Summary) is { } change)
            {
                RewardChanges[pickup.Date] = change;
            }

            if (cart.PromoFor(pickup.Date) is { } code)
            {
                code = await FitAsync(pickup, code);
                await ApplyPromoAsync(pickup, code, switchOffer: true); // it was only kept if they asked for that
            }
            else
            {
                Promos[pickup.Date] = new AppliedPromo(null, 0);
            }
        }
    }

    /// <summary>With fewer bakes in the cart than free ones, the ones too many go back to being saved.</summary>
    private async Task<string> FitAsync(CartPickup pickup, string code)
    {
        if (guest.AccountId is not { } account || MyRewards.FirstOrDefault(m => m.Code == code) is not { } mine ||
            rewards.FirstOrDefault(r => r.Stacks && r.Matches(mine)) is not { } reward ||
            Promotions.MostFree(reward, pickup.Summary, Earlier[pickup.Date].Lines) is var most && (most == 0 || most >= reward.CountIn(mine)))
        {
            return code;
        }

        try
        {
            string fits = (await loyalty.TakeAsync(account, reward.Id, most, OnOtherDates(pickup.Date), canSpend: false)).Code;
            await LoadRewardsAsync();
            return fits;
        }
        catch (ArgumentException)
        {
            return code; // It's in a checkout. The cart says how many this order can use.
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

        if (Cart.Pickups.FirstOrDefault(p => p.Date == PickupDate) is not { } pickup || RewardsFor(pickup).FirstOrDefault(r => r.Reward.Id == rewardId) is not { } row)
        {
            return ShowCart();
        }

        count = Math.Clamp(count, 0, row.Most);
        if (count == 0)
        {
            if (row.On > 0)
            {
                cart.SetPromo(pickup.Date, null);
                Promos[pickup.Date] = new AppliedPromo(null, 0);
            }

            return ShowCart(pickup.Date);
        }

        // Looked at first, so nobody spends points on something that does nothing for this cart.
        var trial = new PromoCode();
        row.Reward.PutOn(trial, count);
        DateOrders earlier = Earlier[pickup.Date];
        bool isSwitch = SwitchOffer && earlier.CanSwitch;
        var promotions = new Promotions(db, calendar);
        string? problem = earlier.Taken is { } taken && !isSwitch ? taken : await promotions.WhyEmailUsedAsync(account, null, pickup.Date, isSwitch);
        try
        {
            if (problem is null)
            {
                PromoOffer offer = isSwitch ? await promotions.PriceSwitchAsync(trial, pickup.Summary, earlier)
                    : Promotions.Price(trial, pickup.Summary, earlier.Lines);
                problem = offer.Applies ? null : offer.Hint;
            }

            if (problem is null)
            {
                // One in a checkout they didn't finish is free again first, or they'd pay points for another.
                List<string> codes = MyRewards.Select(m => m.Code).ToList();
                if (await db.Orders.AnyAsync(o => o.CustomerId == account && o.PaymentStatus == PaymentStatuses.Pending && codes.Contains(o.PromoCode!)) &&
                    await holds.ReleaseForCustomerAsync(account) is { } beingPaid)
                {
                    return RedirectToPage("/CheckoutResult", new { orderId = beingPaid.Id });
                }

                await ApplyPromoAsync(pickup, (await loyalty.TakeAsync(account, rewardId, count, OnOtherDates(pickup.Date))).Code, switchOffer: isSwitch);
                await LoadRewardsAsync();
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
        rewards = await loyalty.RewardsAsync();
        if (Club.IsOn)
        {
            Points = await loyalty.BalanceAsync(account);
            leftToGet = [];
            foreach (LoyaltyReward reward in rewards.Where(r => r.MaxPerCustomer is not null))
            {
                leftToGet[reward.Id] = Math.Max(0, reward.MaxPerCustomer!.Value - await loyalty.TimesTakenAsync(account, reward));
            }
        }
    }

    /// <summary>Works out the discount again each time, because the amount, the code or who is signed in may have changed.</summary>
    private async Task<bool> ApplyPromoAsync(CartPickup pickup, string typed, string? email = null, bool switchOffer = false)
    {
        string code = typed.Trim().ToUpperInvariant();
        try
        {
            await ShowAsync(pickup, await new Promotions(db, calendar).CheckCodeAsync(guest.CustomerId, email, code, pickup.Summary, pickup.Date, Earlier[pickup.Date], switchOffer: switchOffer), code);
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
            offer.Promo.OnlyFor(await db.Products.AsNoTracking().Where(p => offer.Promo.BakeIds.Contains(p.Id)).ToListAsync()), offer.Why, offer.Switch);
    }

    private static bool HasEverything(PickupDaySnapshot day, CartSummary cart) =>
        day.IsOrderable &&
        (day.TotalRemaining ?? int.MaxValue) >= cart.ItemCount &&
        cart.Lines.All(line => day.Items.Any(i => i.Product.Id == line.ProductId && i.MaxOrderableQuantity >= line.Quantity));
}
