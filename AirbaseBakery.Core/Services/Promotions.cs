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

        if (lines.Count == 0)
        {
            return new PromoOffer(promo, Hint: $"{promo.Offer} isn't for the bakes in your cart.");
        }

        PromoStep? reached = null;
        string? hint = null;
        if (promo.Kind == PromoKinds.Amount)
        {
            // Only the highest step counts, and it never repeats.
            reached = promo.Steps.LastOrDefault(s => s.SpendCents <= cart.TotalCents);
            PromoStep? next = promo.Steps.FirstOrDefault(s => s.SpendCents > cart.TotalCents);
            hint = next is null ? null : $"Add {((next.SpendCents - cart.TotalCents) / 100m).ToString("C", Us)} more to get {OfferRules.Dollars(next.OffCents)} off.";
            if (reached is null)
            {
                return new PromoOffer(promo, Hint: hint);
            }
        }
        else if (MissingToMinimum(promo, cart.TotalCents) is { } missing)
        {
            return new PromoOffer(promo, Hint: $"Add {missing} more to get {InSentence(promo)}.");
        }

        if (promo.Kind is PromoKinds.BuyGet or PromoKinds.FreeBake)
        {
            return PriceBuyGet(promo, cart, lines);
        }

        long eligible = lines.Sum(l => l.LineTotalCents);
        long discount = promo.PercentOff is { } percent
            ? (long)Math.Round(eligible * Math.Min(percent, 100) / 100m, MidpointRounding.AwayFromZero)
            : reached?.OffCents ?? 0;
        return Off(promo, cart, Math.Min(discount, eligible)) with { Hint = hint };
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
        if (promo is null || !promo.IsActive)
        {
            throw new ArgumentException("That promo code is not valid.");
        }

        if (await RefusalAsync(promo, customerId, email, cancellationToken) is { } refusal)
        {
            throw new ArgumentException(refusal);
        }

        return Price(promo, cart);
    }

    /// <summary>What the code in a cart gives, or null without one that works. The cart page says why it doesn't.</summary>
    public async Task<PromoOffer?> ForCartAsync(string? customerId, string? code, CartSummary cart, CancellationToken cancellationToken = default)
    {
        try
        {
            return code is null ? null : await CheckCodeAsync(customerId, null, code, cart, cancellationToken);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The main promo on a day, or null when there is none.</summary>
    /// <param name="previewSeason">Shows this season's promo instead, before it starts.</param>
    public async Task<PromoCode?> MainAsync(string? previewSeason = null, CancellationToken cancellationToken = default)
    {
        DateOnly today = calendar.Today;
        return (await MainPromosAsync(cancellationToken)).FirstOrDefault(p =>
            previewSeason is not null ? p.SeasonKey == previewSeason : !(p.StartsOn > today));
    }

    /// <summary>The main promo that already has one of these days, or null when they are free.</summary>
    /// <param name="id">The promo the days are for, which can't be in its own way.</param>
    public async Task<PromoCode?> InTheWayAsync(int id, DateOnly? first, DateOnly? last, CancellationToken cancellationToken = default) =>
        (await MainPromosAsync(cancellationToken)).FirstOrDefault(p =>
            p.Id != id && !(p.StartsOn > last) && !(p.ExpiresOn < (first ?? calendar.Today)));

    /// <summary>The same for a season, whose own earlier promo makes room for the new one.</summary>
    public async Task<PromoCode?> InTheWayAsync(string seasonKey, DateOnly first, DateOnly last, CancellationToken cancellationToken = default) =>
        (await MainPromosAsync(cancellationToken)).FirstOrDefault(p =>
            p.SeasonKey != seasonKey && !(p.StartsOn > last) && !(p.ExpiresOn < first));

    /// <summary>Every main promo that is on or still to come, soonest first.</summary>
    private async Task<List<PromoCode>> MainPromosAsync(CancellationToken cancellationToken)
    {
        DateOnly today = calendar.Today;
        return (await db.PromoCodes.AsNoTracking()
                .Where(p => p.IsAnnounced && p.IsActive && !p.IsRestrictedToRecipients &&
                            (p.ExpiresOn == null || p.ExpiresOn >= today) && (p.MaxUses == null || p.TimesUsed < p.MaxUses))
                .ToListAsync(cancellationToken))
            .OrderBy(p => p.StartsOn ?? DateOnly.MinValue).ThenBy(p => p.Id).ToList();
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
            // A promo that is run again starts over.
            DateTimeOffset since = promo.StartsOn is { } first ? calendar.StartOf(first) : DateTimeOffset.MinValue;
            List<DateTimeOffset> uses = await db.Orders.Where(
                o => o.PromoCode == promo.Code && o.PaymentStatus == PaymentStatuses.Paid &&
                     ((customerId != null && o.CustomerId == customerId) ||
                      (lower != null && o.GuestEmail != null && o.GuestEmail.ToLower() == lower) ||
                      (lower != null && db.Users.Any(u => u.Id == o.CustomerId && u.Email != null && u.Email.ToLower() == lower))))
                .Select(o => o.CreatedAt)
                .ToListAsync(cancellationToken);
            if (uses.Any(at => at >= since))
            {
                return "You've already used that offer.";
            }
        }

        return null;
    }
}
