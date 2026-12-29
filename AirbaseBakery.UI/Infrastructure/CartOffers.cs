using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>The code or reward on one pickup date's order, what it does, and why a typed one doesn't work.</summary>
/// <param name="earlier">Everything they already ordered for the date.</param>
/// <param name="plain">What the cart comes to without a code.</param>
public sealed class DateOffer(DateOrders earlier, OfferQuote plain)
{
    public DateOrders Earlier { get; } = earlier;
    private readonly OfferQuote without = plain;

    public OfferQuote Quote { get; private set; } = plain;

    /// <summary>What they typed, or null when they typed nothing.</summary>
    public string? Code { get; private set; }

    public string? Problem { get; set; }
    public string? Label { get; private set; }
    public string? Hint { get; private set; }
    public string? OnlyFor { get; private set; }

    /// <summary>The free bake to put in the cart to get the offer, when this date has it.</summary>
    public int? AddProductId { get; private set; }

    public long DiscountCents => Quote.Offer?.DiscountCents ?? 0;
    public string? Gift => Quote.Offer?.Gift;

    /// <summary>What it costs to replace the date's earlier offer with this one. Null when they aren't doing that.</summary>
    public OfferCharge? Switch => Quote.Offer?.Switch;

    /// <summary>How much more the order costs than with the earlier offer kept.</summary>
    public long SwitchCostCents => Quote.TotalCents - without.TotalCents;

    public bool HasWorkingCode => Code is not null && Problem is null;

    internal void Use(string code, OfferQuote quote, string label, string? hint, int? addProductId, string? onlyFor) =>
        (Code, Quote, Label, Hint, AddProductId, OnlyFor, Problem) = (code, quote, label, hint, addProductId, onlyFor, null);

    internal void TakeOff(string? problem = null, string? code = null) =>
        (Code, Quote, Label, Hint, AddProductId, OnlyFor, Problem) = (code, without, null, null, null, null, problem);

    /// <summary>What went wrong on the page before this one.</summary>
    internal void Refuse(string problem, string? code) => (Problem, Code) = (problem, code ?? Code);
}

/// <summary>A reward as one order's row shows it.</summary>
/// <param name="Have">How many they have already, without the ones on other orders in the cart.</param>
/// <param name="CanBuy">How many more they have the points for.</param>
/// <param name="Most">The most this order can use.</param>
/// <param name="On">How many are on this order now.</param>
public sealed record RewardRow(LoyaltyReward Reward, int Have, int CanBuy, int Most, int On);

/// <summary>The codes and rewards in a cart. Each pickup date is its own order with one offer. The rules are in <see cref="Promotions"/>.</summary>
public sealed class CartOffers(CartCookie cart, Loyalty loyalty, Promotions promotions, CheckoutHolds holds, StoreDbContext db, GuestCustomer guest)
{
    private readonly Dictionary<DateOnly, DateOffer> dates = [];
    private List<LoyaltyReward> rewards = [];
    private List<PromoCode> mine = [];
    private LoyaltyBalance points = LoyaltyBalance.None;

    public LoyaltyProgram Club { get; private set; } = new();

    public IReadOnlyDictionary<DateOnly, DateOffer> Dates => dates;

    public DateOffer For(CartPickup pickup) => dates[pickup.Date];

    /// <summary>Works everything out for the cart as it is now.</summary>
    /// <param name="canOrder">When not, no rewards are offered, so no points get spent either.</param>
    public async Task LoadAsync(IReadOnlyList<CartPickup> pickups, bool canOrder)
    {
        Club = await loyalty.ProgramAsync();
        if (canOrder && pickups.Count > 0)
        {
            await LoadRewardsAsync();
        }

        foreach (CartPickup pickup in pickups)
        {
            DateOrders earlier = await promotions.OnDateAsync(guest.CustomerId, pickup.Date);
            dates[pickup.Date] = new DateOffer(earlier, await promotions.QuoteAsync(guest.CustomerId, null, null, pickup.Summary, earlier));
            if (cart.PromoFor(pickup.Date) is { } code)
            {
                await UseCodeAsync(pickup, await FitAsync(pickup, code), switchOffer: earlier.IsSwitching(cart.SwitchesFor(pickup.Date)));
            }
        }
    }

    private async Task LoadRewardsAsync()
    {
        if (guest.AccountId is not { } account)
        {
            return;
        }

        mine = await loyalty.UnusedAsync(account);
        rewards = await loyalty.RewardsAsync();
        points = Club.IsOn ? await loyalty.BalanceAsync(account) : LoyaltyBalance.None;
    }

    /// <summary>The rewards they can use on this order.</summary>
    public List<RewardRow> RewardsFor(CartPickup pickup)
    {
        DateOffer offer = For(pickup);
        if (offer.Earlier is { Taken: not null, CanSwitch: false })
        {
            return [];
        }

        HashSet<string> elsewhere = OnOtherDates(pickup.Date);
        string? code = offer.HasWorkingCode ? offer.Code : null;
        var rows = new List<RewardRow>();
        foreach (LoyaltyReward reward in rewards)
        {
            List<PromoCode> saved = mine.Where(m => m.RewardId == reward.Id && !elsewhere.Contains(m.Code)).ToList();
            int have = saved.Sum(reward.CountIn);
            int canBuy = Club.IsOn ? points.Ready / Math.Max(1, reward.Points) : 0;
            int most = (int)Math.Min(Math.Max(1, Promotions.MostFree(reward, pickup.Summary, offer.Earlier.Lines)), (long)have + canBuy);
            if (most > 0)
            {
                rows.Add(new RewardRow(reward, have, canBuy, most, saved.FirstOrDefault(m => m.Code == code) is { } on ? reward.CountIn(on) : 0));
            }
        }

        return rows;
    }

    /// <summary>Whether what is on this order is one of their rewards, rather than a code they typed.</summary>
    public bool IsReward(DateOffer offer) => offer.HasWorkingCode && mine.Any(m => m.Code == offer.Code);

    /// <summary>Works out the discount again each time, because the amount, the code or who is signed in may have changed.</summary>
    /// <returns>Whether it can be used, though it may not take anything off yet.</returns>
    public async Task<bool> UseCodeAsync(CartPickup pickup, string typed, string? email = null, bool switchOffer = false)
    {
        string code = typed.Trim().ToUpperInvariant();
        DateOffer date = For(pickup);
        try
        {
            OfferQuote quote = await promotions.QuoteAsync(guest.CustomerId, email, code, pickup.Summary, date.Earlier, switchOffer);
            PromoOffer offer = quote.Offer!;
            (string? hint, int? gift) = AboutGift(pickup, offer);
            List<Product> onlyFor = offer.Promo.BakeIds.Count == 0 ? []
                : await db.Products.AsNoTracking().Where(p => offer.Promo.BakeIds.Contains(p.Id)).ToListAsync();
            date.Use(code, quote, PickupOrders.NameOnOrder(offer.Promo) ?? $"Promo ({offer.Promo.Code})", hint, gift, offer.Promo.OnlyFor(onlyFor));
            cart.SetPromo(pickup.Date, code, offer.Switch is null && !switchOffer ? null : date.Earlier.WithOffer?.Id); // Also when it takes nothing off yet, so it works once they add what's missing.
            return true;
        }
        catch (ArgumentException ex)
        {
            cart.SetPromo(pickup.Date, null);
            date.TakeOff(ex.Message, code);
            return false;
        }
    }

    /// <summary>What to say about a gift that has to be in the cart first, and which bake that is when they can add it.</summary>
    private static (string? Hint, int? AddProductId) AboutGift(CartPickup pickup, PromoOffer offer)
    {
        if (offer.Applies || offer.Promo.GiftProductId is not { } gift || pickup.Summary.Lines.Any(l => l.ProductId == gift))
        {
            return (offer.Hint, null);
        }

        if (pickup.Day.Items.FirstOrDefault(i => i.Product.Id == gift && i.MaxOrderableQuantity > 0 && !i.IsSoldOut)?.Product is not { } bake)
        {
            return ($"{offer.Promo.GiftName} isn't available for this pickup date.", null);
        }

        return (bake.MinimumQuantity > 1 && offer.Hint is not null
            ? $"{offer.Hint} The smallest order is {bake.MinimumQuantity}, so you pay for {bake.MinimumQuantity - 1}."
            : offer.Hint, gift);
    }

    public void TakeOff(CartPickup pickup, string? problem = null)
    {
        cart.SetPromo(pickup.Date, null);
        For(pickup).TakeOff(problem);
    }

    /// <summary>A reward works once, so using it for one date takes it off the others.</summary>
    public void KeepRewardOnOneDate(DateOnly date)
    {
        if (cart.PromoFor(date) is { } code && mine.Any(r => r.Code == code))
        {
            foreach (DateOnly other in cart.Dates.Where(d => d != date && cart.PromoFor(d) == code).ToList())
            {
                cart.SetPromo(other, null);
            }
        }
    }

    /// <summary>Puts this many of a reward on an order: the ones they have first, then for points. None takes it off.</summary>
    /// <returns>An order that is being paid with the reward right now, which has to finish first. Otherwise null.</returns>
    public async Task<Order?> UseRewardsAsync(string account, CartPickup pickup, int rewardId, int count, bool switchOffer)
    {
        if (RewardsFor(pickup).FirstOrDefault(r => r.Reward.Id == rewardId) is not { } row)
        {
            return null;
        }

        count = Math.Clamp(count, 0, row.Most);
        if (count == 0)
        {
            if (row.On > 0)
            {
                TakeOff(pickup);
            }

            return null;
        }

        DateOffer date = For(pickup);
        bool isSwitch = switchOffer && date.Earlier.CanSwitch;
        try
        {
            // Looked at first, so nobody spends points on something that does nothing for this cart.
            if (await WhyUselessAsync(account, pickup, row.Reward, count, isSwitch) is { } problem)
            {
                date.Problem = problem;
                return null;
            }

            // One in a checkout they didn't finish is free again first, or they'd pay points for another.
            List<string> codes = mine.Select(m => m.Code).ToList();
            if (await db.Orders.AnyAsync(o => o.CustomerId == account && o.PaymentStatus == PaymentStatuses.Pending && codes.Contains(o.PromoCode!)) &&
                await holds.ReleaseForCustomerAsync(account) is { } beingPaid)
            {
                return beingPaid;
            }

            await UseCodeAsync(pickup, (await loyalty.TakeAsync(account, rewardId, count, OnOtherDates(pickup.Date))).Code, switchOffer: isSwitch);
            await LoadRewardsAsync();
        }
        catch (ArgumentException ex)
        {
            date.Problem = ex.Message;
        }

        return null;
    }

    private async Task<string?> WhyUselessAsync(string account, CartPickup pickup, LoyaltyReward reward, int count, bool isSwitch)
    {
        DateOrders earlier = For(pickup).Earlier;
        if (!isSwitch && earlier.Taken is { } taken)
        {
            return taken;
        }

        if (await promotions.WhyEmailUsedAsync(account, null, pickup.Date, isSwitch) is { } used)
        {
            return used;
        }

        var trial = new PromoCode();
        reward.PutOn(trial, count);
        PromoOffer offer = isSwitch
            ? await promotions.PriceSwitchAsync(trial, pickup.Summary, earlier)
            : Promotions.Price(trial, pickup.Summary, earlier.Lines);
        return offer.Applies ? null : offer.Hint;
    }

    /// <summary>With fewer bakes in the cart than free ones, the ones too many go back to being saved.</summary>
    private async Task<string> FitAsync(CartPickup pickup, string code)
    {
        if (guest.AccountId is not { } account || mine.FirstOrDefault(m => m.Code == code) is not { } used ||
            rewards.FirstOrDefault(r => r.Id == used.RewardId) is not { } reward ||
            Promotions.MostFree(reward, pickup.Summary, For(pickup).Earlier.Lines) is var most && (most == 0 || most >= reward.CountIn(used)))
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

    private HashSet<string> OnOtherDates(DateOnly date) => cart.Dates.Where(d => d != date).Select(cart.PromoFor).OfType<string>().ToHashSet();
}
