using System.Globalization;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>What a promo does for one cart.</summary>
/// <param name="Gift">Something to pack that isn't in the cart.</param>
/// <param name="Hint">What to do to get it, or to get more of it. For the customer.</param>
public sealed record PromoOffer(PromoCode Promo, long DiscountCents = 0, string? Gift = null, string? Hint = null)
{
    public bool Applies => DiscountCents > 0 || Gift is not null;
    public long ValueCents => DiscountCents + (Gift is null ? 0 : Promo.GiftCostCents ?? 0);
}

/// <summary>The rules for promos: who may use one, when, and what it takes off. An order gets one.</summary>
public sealed class Promotions(StoreDbContext db, StoreCalendar calendar)
{
    /// <summary>Stripe can't charge less than this, so an order that comes to less is free.</summary>
    public const long SmallestChargeCents = 50;

    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    /// <summary>What a promo gives for this cart, without looking at who is asking.</summary>
    public static PromoOffer Price(PromoCode promo, CartSummary cart)
    {
        List<CartLine> lines = cart.Lines.Where(l => promo.BakeIds.Count == 0 || promo.BakeIds.Contains(l.ProductId)).ToList();
        if (promo.Kind == PromoKinds.Gift)
        {
            return PriceGift(promo, cart);
        }

        if (MissingToMinimum(promo, cart.TotalCents) is { } missing)
        {
            return new PromoOffer(promo, Hint: $"Add {missing} more to get {InSentence(promo)}.");
        }

        if (lines.Count == 0)
        {
            return new PromoOffer(promo, Hint: $"{promo.Offer} isn't for the bakes in your cart.");
        }

        if (promo.Kind is PromoKinds.BuyGet or PromoKinds.FreeBake)
        {
            return PriceBuyGet(promo, cart, lines);
        }

        long eligible = lines.Sum(l => l.LineTotalCents);
        long discount = promo.PercentOff is { } percent
            ? (long)Math.Round(eligible * Math.Min(percent, 100) / 100m, MidpointRounding.AwayFromZero)
            : promo.AmountOffCents ?? 0;
        return Off(promo, cart, Math.Min(discount, eligible));
    }

    /// <summary>Every full set makes the cheapest ones in the whole cart free.</summary>
    private static PromoOffer PriceBuyGet(PromoCode promo, CartSummary cart, List<CartLine> lines)
    {
        int free = Math.Max(1, promo.FreeQuantity ?? 1);
        int buy = promo.BuyQuantity ?? 0;
        int set = buy + free;
        List<long> prices = lines.SelectMany(l => l.UnitPrices()).Order().ToList();
        int most = buy == 0 ? free : promo.MaxFree ?? int.MaxValue;
        int count = Math.Min(buy == 0 ? prices.Count : prices.Count / set * free, most);
        int over = prices.Count % set;
        string? hint = buy == 0 ? count is > 0 && count < free ? $"Add {free - count} more and you get {free} free." : null
            : count >= most ? null
            : count == 0 ? $"Add {set - over} more and the cheapest {(free == 1 ? "one is" : $"{free} are")} free."
            : over >= buy ? $"Add {set - over} more and you get {(set - over == 1 ? "another one" : $"{set - over} more")} free."
            : null;
        return Off(promo, cart, prices.Take(count).Sum()) with { Hint = hint };
    }

    private static PromoOffer PriceGift(PromoCode promo, CartSummary cart)
    {
        CartLine? line = cart.Lines.FirstOrDefault(l => l.ProductId == promo.GiftProductId);
        long worth = line?.UnitPrices().Min() ?? 0;
        if (MissingToMinimum(promo, cart.TotalCents - worth) is { } missing)
        {
            return new PromoOffer(promo, Hint: $"Add {missing} more to get a free {promo.GiftName}.");
        }

        return promo.GiftProductId is null ? new PromoOffer(promo, Gift: promo.GiftName)
            : line is null ? new PromoOffer(promo, Hint: $"Add {promo.GiftName} to your cart and you get one free.")
            : Off(promo, cart, worth);
    }

    private static PromoOffer Off(PromoCode promo, CartSummary cart, long discountCents)
    {
        long left = cart.TotalCents - discountCents;
        return new PromoOffer(promo, left < SmallestChargeCents && discountCents > 0 ? cart.TotalCents : discountCents);
    }

    private static string? MissingToMinimum(PromoCode promo, long totalCents) =>
        promo.MinimumCents > totalCents ? ((promo.MinimumCents.Value - totalCents) / 100m).ToString("C", Us) : null;

    private static string InSentence(PromoCode promo) => char.ToLowerInvariant(promo.Offer[0]) + promo.Offer[1..];

    /// <summary>What a typed code does for this cart.</summary>
    /// <param name="customerId">The account or guest, or null when they aren't known yet.</param>
    /// <param name="email">A guest's address, once they've typed it.</param>
    /// <exception cref="ArgumentException">The code can't be used. The message is for the customer.</exception>
    public async Task<PromoOffer> CheckCodeAsync(
        string? customerId, string? email, string code, CartSummary cart, CancellationToken cancellationToken = default)
    {
        string normalized = code.Trim().ToUpperInvariant();
        PromoCode? promo = await db.PromoCodes.AsNoTracking().Include(x => x.Recipients)
            .FirstOrDefaultAsync(x => x.Code == normalized, cancellationToken);
        if (promo is null || !promo.IsActive || promo.IsAutomatic)
        {
            throw new ArgumentException("That promo code is not valid.");
        }

        if (await RefusalAsync(promo, customerId, email, cancellationToken) is { } refusal)
        {
            throw new ArgumentException(refusal);
        }

        PromoOffer offer = Price(promo, cart);
        if (offer.Applies && await BestAutomaticAsync(customerId, email, cart, cancellationToken) is { Applies: true } own && own.ValueCents > offer.ValueCents)
        {
            throw new ArgumentException($"{own.Promo.DisplayName} already saves you more than that code, and an order gets one offer.");
        }

        return offer;
    }

    /// <summary>The offer that comes off by itself: the one worth most, or else the one they could still get.</summary>
    public async Task<PromoOffer?> BestAutomaticAsync(
        string? customerId, string? email, CartSummary cart, CancellationToken cancellationToken = default)
    {
        List<PromoCode> automatic = await db.PromoCodes.AsNoTracking().Include(x => x.Recipients)
            .Where(x => x.IsAutomatic && x.IsActive).OrderBy(x => x.Id).ToListAsync(cancellationToken);
        var offers = new List<PromoOffer>();
        foreach (PromoCode promo in automatic)
        {
            if (await RefusalAsync(promo, customerId, email, cancellationToken) is null)
            {
                offers.Add(Price(promo, cart));
            }
        }

        return offers.OrderByDescending(o => o.Applies).ThenByDescending(o => o.ValueCents).FirstOrDefault();
    }

    /// <summary>The offer a cart has now: its code when that works, or else the best one that needs no code.</summary>
    public async Task<PromoOffer?> ForCartAsync(string? customerId, string? code, CartSummary cart, CancellationToken cancellationToken = default)
    {
        try
        {
            if (code is not null)
            {
                return await CheckCodeAsync(customerId, null, code, cart, cancellationToken);
            }
        }
        catch (ArgumentException)
        {
            // The cart page says why.
        }

        return await BestAutomaticAsync(customerId, null, cart, cancellationToken);
    }

    /// <summary>Offers to announce in the shop: running now and for anyone.</summary>
    public async Task<List<PromoCode>> AnnouncedAsync(CancellationToken cancellationToken = default)
    {
        List<PromoCode> automatic = await db.PromoCodes.AsNoTracking()
            .Where(x => x.IsAutomatic && x.IsActive && !x.IsRestrictedToRecipients).OrderBy(x => x.Id).ToListAsync(cancellationToken);
        return automatic.Where(p => !(p.StartsOn > calendar.Today) && !(p.ExpiresOn < calendar.Today) && !(p.TimesUsed >= p.MaxUses)).ToList();
    }

    /// <summary>
    /// Whether a limited promo is in another checkout of the same customer that isn't paid yet. Starting checkout closes
    /// their earlier one, so this is for two opened at the same moment, which could otherwise both be paid. It goes by the
    /// customer and not by a typed email, or anyone could block someone else's offer by typing theirs.
    /// </summary>
    public async Task<bool> IsInAnotherCheckoutAsync(PromoCode promo, string customerId, CancellationToken cancellationToken = default) =>
        (promo.MaxUses is > 0 || promo.OncePerCustomer) &&
        await db.Orders.AnyAsync(o => o.PromoCode == promo.Code && o.PaymentStatus == PaymentStatuses.Pending && o.CustomerId == customerId, cancellationToken);

    /// <summary>Why this person can't use it, or null when they can.</summary>
    private async Task<string?> RefusalAsync(PromoCode promo, string? customerId, string? email, CancellationToken cancellationToken)
    {
        if (promo.StartsOn > calendar.Today)
        {
            return $"That promo code starts on {promo.StartsOn.Value.ToString("MMMM d", Us)}.";
        }

        if (promo.ExpiresOn < calendar.Today)
        {
            return "That promo code has expired.";
        }

        if (promo.MaxUses is > 0)
        {
            // Checkouts other customers are paying for right now count too, or a one-use code could be used by several.
            int inCheckout = await db.Orders.CountAsync(
                o => o.PromoCode == promo.Code && o.PaymentStatus == PaymentStatuses.Pending && o.CustomerId != customerId,
                cancellationToken);
            if (promo.TimesUsed + inCheckout >= promo.MaxUses.Value)
            {
                return "That promo code has reached its usage limit.";
            }
        }

        bool isGuest = customerId is null || customerId.StartsWith(Order.GuestPrefix, StringComparison.Ordinal);
        string? address = isGuest
            ? email?.Trim()
            : await db.Users.AsNoTracking().Where(u => u.Id == customerId).Select(u => u.Email).FirstOrDefaultAsync(cancellationToken);
        if (promo.IsRestrictedToRecipients)
        {
            // The address a guest types isn't proof of who they are.
            if (isGuest)
            {
                return "Sign in to use that promo code.";
            }

            bool allowed = promo.Recipients.Any(r =>
                (!string.IsNullOrEmpty(r.UserId) && string.Equals(r.UserId, customerId, StringComparison.Ordinal)) ||
                // An address alone isn't proof of who someone is, so it only counts when no account was picked.
                (string.IsNullOrEmpty(r.UserId) && !string.IsNullOrWhiteSpace(address) && string.Equals(r.Email, address, StringComparison.OrdinalIgnoreCase)));
            if (!allowed)
            {
                return "This promo code is reserved for specific customers.";
            }
        }

        if (promo.OncePerCustomer)
        {
            string? lower = string.IsNullOrWhiteSpace(address) ? null : address.ToLowerInvariant();
            bool used = await db.Orders.AnyAsync(
                o => o.PromoCode == promo.Code && o.PaymentStatus == PaymentStatuses.Paid &&
                     ((customerId != null && o.CustomerId == customerId) ||
                      (lower != null && o.GuestEmail != null && o.GuestEmail.ToLower() == lower) ||
                      (lower != null && db.Users.Any(u => u.Id == o.CustomerId && u.Email != null && u.Email.ToLower() == lower))),
                cancellationToken);
            if (used)
            {
                return "You've already used that offer.";
            }
        }

        return null;
    }
}
