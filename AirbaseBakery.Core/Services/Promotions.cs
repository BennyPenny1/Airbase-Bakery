using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>What a promo does for one cart.</summary>
/// <param name="Gift">Something to pack that isn't in the cart.</param>
/// <param name="Hint">What to do to get it, or to get more of it. For the customer.</param>
/// <param name="Why">Which bake is free and why. For the customer.</param>
/// <param name="Switch">What it costs to take off the earlier offer this one replaces.</param>
public sealed record PromoOffer(PromoCode Promo, long DiscountCents = 0, string? Gift = null, string? Hint = null, string? Why = null, OfferCharge? Switch = null)
{
    public bool Applies => DiscountCents > 0 || Gift is not null;
}

/// <summary>What a cart pays back of an earlier offer for its pickup date.</summary>
/// <param name="Kind">One of <see cref="OfferCharges"/>.</param>
/// <param name="Name">What it's called on the order.</param>
/// <param name="Why">For the customer.</param>
public sealed record OfferCharge(string Kind, long Cents, string Name, string Why);

/// <summary>What a cart comes to for one pickup date. The catalog, the cart and the order all use this.</summary>
/// <param name="Offer">What the code does, which can be nothing yet. Null without a code.</param>
/// <param name="Charge">What it pays back of an earlier offer for the date.</param>
public sealed record OfferQuote(long CartCents, PromoOffer? Offer, OfferCharge? Charge)
{
    public long TotalCents => CartCents + (Charge?.Cents ?? 0) - (Offer?.DiscountCents ?? 0);
}

/// <summary>What a customer already ordered for a pickup date. Everything for one date counts as one order, however many times they paid.</summary>
public sealed class DateOrders(DateOnly date, IReadOnlyList<Order> orders)
{
    public DateOnly Date => date;

    /// <summary>The order that used this date's one promo or reward, or null when it's still free to use. After a switch, the last one.</summary>
    public Order? WithOffer { get; } = orders.LastOrDefault(o => o.PromoCode is not null);

    /// <summary>What the offer still takes off, after a free bake moved to a cheaper one.</summary>
    public long OfferCents => WithOffer is null ? 0
        : WithOffer.DiscountCents - orders.Where(o => o.Id > WithOffer.Id).Sum(o => o.RewardChangeCents);

    /// <summary>A gift can't be handed back, so that stays.</summary>
    public bool CanSwitch => OfferCents > 0 && WithOffer!.GiftName is null;

    /// <summary>Whether they asked to replace the offer this date has now. A cart that moved, or a sign-in, can bring in another one they never saw.</summary>
    /// <param name="orderId">The order whose offer they asked to replace.</param>
    public bool IsSwitching(int? orderId) => orderId is not null && WithOffer?.Id == orderId;

    /// <summary>Why another offer can't be used, or null when it can.</summary>
    public string? Taken => WithOffer is null ? null
        : $"You already used {WithOffer.PromoName ?? WithOffer.PromoCode} for {Format.MonthDay(date)}.";

    /// <summary>The bakes, as they'd be in a cart. A lower price for extras is spread over all of them.</summary>
    public List<CartLine> Lines { get; } = orders.SelectMany(o => o.Bakes)
        .Where(i => i.Quantity > 0)
        .Select(i => new CartLine(i.ProductId ?? 0, i.ProductName, null, (int)(i.GetLineTotalCents() / i.Quantity), i.Quantity, ExplicitLineTotalCents: i.GetLineTotalCents()))
        .ToList();

    /// <summary>What is left of the reward after earlier changes.</summary>
    public long RewardCents => WithOffer is { IsReward: true } ? OfferCents : 0;
}

/// <summary>The rules for promos: who may use one, when, and what it takes off. A customer gets one for each pickup date.</summary>
public sealed class Promotions(StoreDbContext db, StoreCalendar calendar)
{
    /// <summary>Stripe can't charge less than this, so an order that comes to less is free.</summary>
    public const long SmallestChargeCents = 50;

    private const string RewardMovedName = "Free bake is now ";

    /// <summary>What a promo gives for this cart, without looking at who is asking.</summary>
    /// <param name="earlier">What they already ordered for the same date. A free bake is the cheapest of that and the cart together.</param>
    public static PromoOffer Price(PromoCode promo, CartSummary cart, IReadOnlyList<CartLine>? earlier = null)
    {
        List<CartLine> lines = Eligible(promo, cart.Lines);
        if (promo.Kind == PromoKinds.FreeBake)
        {
            lines.AddRange(Eligible(promo, earlier ?? []));
        }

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
            hint = next is null ? null : $"Add {Format.Money(next.SpendCents - cart.TotalCents)} more to get {OfferRules.Dollars(next.OffCents)} off.";
            if (reached is null)
            {
                return new PromoOffer(promo, Hint: hint);
            }
        }
        else if (MissingToMinimum(promo, cart.TotalCents) is { } missing)
        {
            return new PromoOffer(promo, Hint: $"Add {missing} more to get {InSentence(promo)}.");
        }

        if (promo.Kind == PromoKinds.FreeBake)
        {
            (long price, string name) = Cheapest(lines)[0];
            bool isEarlier = cart.Lines.All(l => l.Name != name);
            return PriceBuyGet(promo, cart, lines) with
            {
                Why = promo.FreeQuantity > 1 ? "Your cheapest bakes are the free ones."
                    : $"Your cheapest bake is the free one: {name}, {Format.Money(price)}{(isEarlier ? ", from your earlier order" : string.Empty)}."
            };
        }

        if (promo.Kind == PromoKinds.BuyGet)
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
        return Off(promo, cart, Math.Min(prices.Take(count).Sum(), cart.TotalCents)) with { Hint = hint };
    }

    /// <summary>How many free bakes this order can use without wasting one: never more than there are, or more than the cart comes to.</summary>
    /// <param name="earlier">What they already ordered for the same date.</param>
    public static int MostFree(OfferRules offer, CartSummary cart, IReadOnlyList<CartLine>? earlier = null)
    {
        long left = cart.TotalCents;
        List<long> prices = Eligible(offer, cart.Lines).Concat(Eligible(offer, earlier ?? [])).SelectMany(l => l.UnitPrices()).Order().ToList();
        return Math.Max(Math.Min(1, prices.Count), prices.TakeWhile(p => (left -= p) >= 0).Count());
    }

    private static List<CartLine> Eligible(OfferRules promo, IEnumerable<CartLine> lines) =>
        lines.Where(l => promo.BakeIds.Count == 0 || promo.BakeIds.Contains(l.ProductId)).ToList();

    private static List<(long Price, string Name)> Cheapest(IEnumerable<CartLine> lines) =>
        lines.SelectMany(l => l.UnitPrices().Select(p => (p, l.Name))).OrderBy(x => x.p).ToList();

    /// <summary>
    /// Everything this customer has paid for on a date. Orders that were refunded don't count, so cancelling frees the offer again.
    /// </summary>
    public async Task<DateOrders> OnDateAsync(string? customerId, DateOnly date, CancellationToken cancellationToken = default) =>
        new(date, customerId is null ? [] : await db.Orders.AsNoTracking().Include(o => o.Items)
            .Where(o => o.CustomerId == customerId && o.PickupDate == date && !o.IsCustomOrder &&
                        (o.PaymentStatus == PaymentStatuses.Paid || o.PaymentStatus == PaymentStatuses.Refunding))
            .OrderBy(o => o.Id)
            .ToListAsync(cancellationToken));

    /// <summary>
    /// What the cart pays because it has a cheaper bake than the one that was free on an earlier order for the date, or null.
    /// Without this, someone could get an expensive bake free and then order the cheap ones.
    /// </summary>
    private async Task<OfferCharge?> RewardMovedAsync(DateOrders earlier, CartSummary cart, CancellationToken cancellationToken = default)
    {
        if (earlier.RewardCents <= 0 || cart.IsEmpty)
        {
            return null;
        }

        string? code = earlier.WithOffer!.PromoCode;
        PromoCode? promo = await db.PromoCodes.AsNoTracking().FirstOrDefaultAsync(p => p.Code == code, cancellationToken);
        if (promo?.Kind != PromoKinds.FreeBake)
        {
            return null;
        }

        int free = Math.Max(1, promo.FreeQuantity ?? 1);
        List<(long Price, string Name)> before = Cheapest(Eligible(promo, earlier.Lines));
        List<(long Price, string Name)> after = Cheapest(Eligible(promo, earlier.Lines.Concat(cart.Lines)));
        if (before.Count == 0)
        {
            return null;
        }

        long was = Math.Min(before.Take(free).Sum(x => x.Price), earlier.RewardCents);
        long change = was - after.Take(free).Sum(x => x.Price);
        if (change <= 0)
        {
            return null;
        }

        return free > 1
            ? new OfferCharge(OfferCharges.RewardMoved, change, $"{RewardMovedName}a cheaper one", $"Free bakes are always the cheapest ones you order for a pickup date. You're adding cheaper ones, so those are free now and you pay the {Format.Money(change)} difference.")
            : new OfferCharge(
                OfferCharges.RewardMoved,
                change,
                $"{RewardMovedName}{(after[0].Name.Length > 60 ? "a cheaper one" : after[0].Name)}",
                $"A free bake is always the cheapest one you order for a pickup date. That was {before[0].Name} at {Format.Money(was)}. You're adding {after[0].Name} at {Format.Money(after[0].Price)}, so that one is free now and you pay the {Format.Money(change)} difference.");
    }

    /// <summary>Whether the free bakes on a date's orders are the cheapest ones, which can change when one of its orders is cancelled.</summary>
    public async Task<bool> IsRewardRightAsync(DateOrders orders, CancellationToken cancellationToken = default)
    {
        if (orders.RewardCents <= 0)
        {
            return true;
        }

        string? code = orders.WithOffer!.PromoCode;
        PromoCode? promo = await db.PromoCodes.AsNoTracking().FirstOrDefaultAsync(p => p.Code == code, cancellationToken);
        return promo?.Kind != PromoKinds.FreeBake ||
               Math.Abs(orders.RewardCents - Cheapest(Eligible(promo, orders.Lines)).Take(Math.Max(1, promo.FreeQuantity ?? 1)).Sum(x => x.Price)) < SmallestChargeCents;
    }

    /// <summary>
    /// What another offer gives when it replaces the one this date has. It covers everything ordered for the date, and the old
    /// one is paid back. It can't take off more than the cart comes to, because that would mean paying money out.
    /// </summary>
    /// <exception cref="ArgumentException">It can't be switched. The message is for the customer.</exception>
    public async Task<PromoOffer> PriceSwitchAsync(PromoCode promo, CartSummary cart, DateOrders earlier, CancellationToken cancellationToken = default)
    {
        Order old = earlier.WithOffer!;
        if (!earlier.CanSwitch)
        {
            throw new ArgumentException($"{earlier.Taken} It can't be switched.");
        }

        if (promo.Code.Length > 0 && promo.Code == old.PromoCode)
        {
            throw new ArgumentException("That's the one you already have.");
        }

        PromoOffer offer = Price(promo, new CartSummary([.. earlier.Lines, .. cart.Lines], []));
        if (!offer.Applies)
        {
            return offer;
        }

        if (offer.DiscountCents > cart.TotalCents)
        {
            throw new ArgumentException($"That takes {Format.Money(offer.DiscountCents)} off everything you ordered for this date, which is more than you're adding now. Add {Format.Money(offer.DiscountCents - cart.TotalCents)} more to switch.");
        }

        if (cart.TotalCents + earlier.OfferCents - offer.DiscountCents < SmallestChargeCents)
        {
            throw new ArgumentException("Add one more bake to switch.");
        }

        string name = old.PromoName ?? old.PromoCode!;
        int? points = old.IsReward
            ? await db.PromoCodes.Where(p => p.Code == old.PromoCode).Select(p => p.RewardPoints).FirstOrDefaultAsync(cancellationToken)
            : null;
        string back = points is > 0
            ? $" Your {(await db.LoyaltyPrograms.AsNoTracking().OrderBy(p => p.Id).FirstOrDefaultAsync(cancellationToken) ?? new LoyaltyProgram()).Points(points.Value)} come back after your pickup."
            : string.Empty;
        return offer with
        {
            Switch = new OfferCharge(
                old.IsReward ? OfferCharges.RewardBack : OfferCharges.PromoBack,
                earlier.OfferCents,
                (old.IsReward ? "Reward taken off: " : "Promo taken off: ") + (name.Length > 100 ? name[..100] : name),
                $"Each pickup date gets one offer. The new one covers everything you ordered for this date, so you pay back the {Format.Money(earlier.OfferCents)} the old one took off.{back}")
        };
    }

    /// <summary>Why someone with this email can't use an offer for the date, such as a guest who checks out again. Null when they can.</summary>
    /// <param name="isSwitch">They are switching offers, so their own orders don't count.</param>
    public async Task<string?> WhyEmailUsedAsync(string? customerId, string? email, DateOnly date, bool isSwitch, CancellationToken cancellationToken = default)
    {
        string? address = await AddressAsync(customerId, email, cancellationToken);
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        string? switchingId = isSwitch ? customerId : null;
        string lower = address.Trim().ToLowerInvariant();
        bool used = await db.Orders.AnyAsync(
            o => o.PickupDate == date && !o.IsCustomOrder && o.PromoCode != null && (switchingId == null || o.CustomerId != switchingId) &&
                 (o.PaymentStatus == PaymentStatuses.Paid || o.PaymentStatus == PaymentStatuses.Refunding) &&
                 ((o.GuestEmail != null && o.GuestEmail.ToLower() == lower) ||
                  db.Users.Any(u => u.Id == o.CustomerId && u.Email != null && u.Email.ToLower() == lower)),
            cancellationToken);
        return used ? $"Each pickup date gets one code or reward, and you already used one for {Format.MonthDay(date)}." : null;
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
        promo.MinimumCents > totalCents ? Format.Money(promo.MinimumCents.Value - totalCents) : null;

    private static string InSentence(PromoCode promo) => char.ToLowerInvariant(promo.Offer[0]) + promo.Offer[1..];

    /// <summary>What a typed code does for this cart.</summary>
    /// <param name="customerId">The account or guest, or null when they aren't known yet.</param>
    /// <param name="email">A guest's address, once they've typed it.</param>
    /// <param name="date">The pickup date, which gets one offer.</param>
    /// <param name="earlier">What they already ordered for it.</param>
    /// <param name="switchOffer">They asked to replace the offer the date already has.</param>
    /// <exception cref="ArgumentException">The code can't be used. The message is for the customer.</exception>
    public async Task<PromoOffer> CheckCodeAsync(
        string? customerId, string? email, string code, CartSummary cart, DateOnly date, DateOrders earlier, CancellationToken cancellationToken = default,
        bool switchOffer = false)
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

        bool isSwitch = switchOffer && earlier.WithOffer is not null;
        if (earlier.Taken is { } taken && !isSwitch)
        {
            throw new ArgumentException(taken);
        }

        if (await WhyEmailUsedAsync(customerId, email, date, isSwitch, cancellationToken) is { } used)
        {
            throw new ArgumentException(used);
        }

        if (promo is { RewardId: not null, Kind: PromoKinds.FreeBake, FreeQuantity: > 1 } &&
            MostFree(promo, cart, earlier.Lines) is > 0 and var most && most < promo.FreeQuantity)
        {
            throw new ArgumentException(TooMany(most)); // or the others would be used up for nothing
        }

        return isSwitch ? await PriceSwitchAsync(promo, cart, earlier, cancellationToken) : Price(promo, cart, earlier.Lines);
    }

    public static string TooMany(int most) => $"You can use {most} free {(most == 1 ? "bake" : "bakes")} on this order.";

    /// <summary>What a cart comes to. An order gets the same answer when it is placed, so nobody pays anything else than they saw.</summary>
    /// <param name="email">A guest's address, once they've typed it.</param>
    /// <param name="code">Null or blank for none.</param>
    /// <param name="earlier">What they already ordered for the date.</param>
    /// <param name="switchOffer">They asked to replace the offer the date already has.</param>
    /// <exception cref="ArgumentException">The code can't be used. The message is for the customer.</exception>
    public async Task<OfferQuote> QuoteAsync(
        string? customerId, string? email, string? code, CartSummary cart, DateOrders earlier, bool switchOffer = false, CancellationToken cancellationToken = default)
    {
        PromoOffer? offer = string.IsNullOrWhiteSpace(code)
            ? null
            : await CheckCodeAsync(customerId, email, code, cart, earlier.Date, earlier, cancellationToken, switchOffer);
        return new OfferQuote(cart.TotalCents, offer, offer?.Switch ?? await RewardMovedAsync(earlier, cart, cancellationToken));
    }

    /// <summary>What a date's cart comes to, with its code if that works. The cart page says why it doesn't.</summary>
    /// <param name="switches"><inheritdoc cref="DateOrders.IsSwitching" path="/param"/></param>
    public async Task<long> TotalAsync(string? customerId, string? code, int? switches, CartSummary cart, DateOnly date, CancellationToken cancellationToken = default)
    {
        DateOrders earlier = await OnDateAsync(customerId, date, cancellationToken);
        try
        {
            return (await QuoteAsync(customerId, null, code, cart, earlier, earlier.IsSwitching(switches), cancellationToken)).TotalCents;
        }
        catch (ArgumentException)
        {
            return (await QuoteAsync(customerId, null, null, cart, earlier, cancellationToken: cancellationToken)).TotalCents;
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

    private static bool IsGuest(string? customerId) => customerId is null || customerId.StartsWith(Order.GuestPrefix, StringComparison.Ordinal);

    public async Task<string?> AddressAsync(string? customerId, string? email, CancellationToken cancellationToken) =>
        IsGuest(customerId)
            ? email?.Trim()
            : await db.Users.AsNoTracking().Where(u => u.Id == customerId).Select(u => u.Email).FirstOrDefaultAsync(cancellationToken);

    /// <summary>Why this person can't use it, or null when they can.</summary>
    private async Task<string?> RefusalAsync(PromoCode promo, string? customerId, string? email, CancellationToken cancellationToken)
    {
        if (promo.StartsOn > calendar.Today)
        {
            return $"That promo code starts on {Format.MonthDay(promo.StartsOn.Value)}.";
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

        bool isGuest = IsGuest(customerId);
        string? address = await AddressAsync(customerId, email, cancellationToken);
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
            if (allowed && promo.Recipients.All(r => r.UserId != customerId) &&
                !await db.Users.AnyAsync(u => u.Id == customerId && u.EmailConfirmed, cancellationToken))
            {
                return "Confirm your email in your account settings to use that promo code.";
            }

            if (!allowed)
            {
                return "This promo code is reserved for specific customers.";
            }
        }

        if (promo.OncePerCustomer)
        {
            DateOnly today = calendar.Today;
            string? lower = string.IsNullOrWhiteSpace(address) ? null : address.ToLowerInvariant();
            // A promo that is run again starts over.
            DateTimeOffset since = promo.StartsOn is { } first ? calendar.StartOf(first) : DateTimeOffset.MinValue;
            List<DateTimeOffset> uses = await db.Orders.Where(
                o => o.PromoCode == promo.Code && o.PaymentStatus == PaymentStatuses.Paid &&
                     ((customerId != null && o.CustomerId == customerId) ||
                      (lower != null && o.GuestEmail != null && o.GuestEmail.ToLower() == lower) ||
                      (lower != null && db.Users.Any(u => u.Id == o.CustomerId && u.Email != null && u.Email.ToLower() == lower))) &&
                     // They switched to another offer, which can't be undone once the pickup is over.
                     !(o.PickupDate < today && db.Orders.Any(n => n.Id > o.Id && n.CustomerId == o.CustomerId && n.PickupDate == o.PickupDate &&
                         n.PaymentStatus == PaymentStatuses.Paid && n.Items.Any(i => i.Charge == OfferCharges.PromoBack))))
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
