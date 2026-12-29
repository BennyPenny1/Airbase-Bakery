using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>The rolls in the cart for one pickup date. Paid for and collected as one order.</summary>
public sealed record CartPickup(PickupDaySnapshot Day, CartSummary Summary)
{
    public DateOnly Date => Day.PickupDay.Date;
}

/// <param name="Changed">Something sold out or closed just now, so this isn't what the customer last saw.</param>
public sealed record LiveCart(List<CartPickup> Pickups, List<PickupDaySnapshot> Upcoming, bool Changed)
{
    public static readonly LiveCart Empty = new([], [], false);
    public int ItemCount => Pickups.Sum(p => p.Summary.ItemCount);
    public long TotalCents => Pickups.Sum(p => p.Summary.TotalCents);
}

/// <summary>
/// Single source of truth for the live shopping cart across the top bar badge, Catalog, and Cart page.
/// Checks what is in the cookie against active products and open pickup dates and takes out what can't be ordered
/// any more, so the displayed count can never get out of sync with what is actually orderable.
/// </summary>
public sealed class LiveCartService(
    CartCookie cart,
    CartPricing pricing,
    PickupScheduleService schedule,
    StoreDbContext db,
    GuestCustomer customer)
{
    private LiveCart? cached;

    public async Task<LiveCart> GetAsync(CancellationToken cancellationToken = default) =>
        cached ??= await LoadAsync(cancellationToken);

    private async Task<LiveCart> LoadAsync(CancellationToken cancellationToken)
    {
        if (customer is { AccountId: { } account, GuestId: { } guest })
        {
            // They signed in halfway through checkout: the rolls being held are still theirs.
            await db.Orders.Where(o => o.CustomerId == guest && o.PaymentStatus == PaymentStatuses.Pending)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(o => o.CustomerId, account)
                        .SetProperty(o => o.GuestName, (string?)null)
                        .SetProperty(o => o.GuestEmail, (string?)null)
                        .SetProperty(o => o.GuestKey, (string?)null),
                    cancellationToken);
        }

        string? customerId = customer.CustomerId;
        schedule.CurrentCustomerId = customerId;
        pricing.CurrentCustomerId = customerId;
        await RemovePaidAsync(cancellationToken);
        if (cart.Dates.Count == 0)
        {
            return LiveCart.Empty;
        }

        List<PickupDaySnapshot> upcoming = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false, cancellationToken);
        var pickups = new List<CartPickup>();
        bool changed = false;
        foreach (DateOnly date in cart.Dates)
        {
            IReadOnlyDictionary<int, int> wanted = cart.Read(date);
            PickupDaySnapshot? day = upcoming.FirstOrDefault(d => d.PickupDay.Date == date && !d.IsOrderCutoffPassed);
            // Never mixed into a date that already has rolls: those are another order.
            day ??= upcoming.FirstOrDefault(d => d.IsOrderable && !cart.Dates.Contains(d.PickupDay.Date));
            if (day is null)
            {
                cart.Replace(date, new Dictionary<int, int>());
                cart.AddNotice($"Ordering closed for {Format.Date(date)}, so those bakes were taken out of your cart.");
                changed = true;
                continue;
            }

            DateOnly now = day.PickupDay.Date;
            CartSummary summary = await pricing.PriceAsync(wanted, now, cancellationToken);
            if (summary.IsEmpty)
            {
                cart.Replace(date, new Dictionary<int, int>());
                cart.AddNotice(Gone(day, wanted, []) ?? $"Sorry, the bakes you picked are gone for {Format.Date(now)}.");
                changed = true;
                continue;
            }

            Dictionary<int, int> offered = summary.Lines.ToDictionary(l => l.ProductId, l => l.Quantity);
            bool amountsChanged = offered.Count != wanted.Count || offered.Any(kv => wanted.GetValueOrDefault(kv.Key) != kv.Value);
            if (now != date)
            {
                cart.Move(date, now, offered);
                cart.AddNotice($"Ordering closed for {Format.Date(date)}, so those bakes moved to {Format.Date(now)}. Check that the day and place work for you.");
                changed = true;
            }
            else if (amountsChanged)
            {
                cart.Replace(date, offered);
                changed = true;
            }

            if (amountsChanged)
            {
                cart.AddNotice(Gone(day, wanted, summary.Lines) ??
                    (summary.UnavailableProductIds.Count > 0
                    ? $"Some bakes are no longer on sale for {Format.Date(now)}, so they were taken out of your cart."
                    : $"An amount for {Format.Date(now)} changed to fit the limit for that bake."));
            }

            pickups.Add(new CartPickup(day, summary));
        }

        return new LiveCart(pickups.OrderBy(p => p.Date).ToList(), upcoming, changed);
    }

    /// <summary>Which bakes other customers got first, or this one has all of, by name. Null when that isn't why the cart changed.</summary>
    private static string? Gone(PickupDaySnapshot day, IReadOnlyDictionary<int, int> wanted, IReadOnlyList<CartLine> kept)
    {
        string date = Format.Date(day.PickupDay.Date);
        var said = new List<string>();
        string sold = string.Join(" and ", day.Items.Where(i => i.IsSoldOut && wanted.ContainsKey(i.Product.Id)).Select(i => i.Product.Name));
        if (sold.Length > 0)
        {
            said.Add($"Sorry, someone beat you to the last {sold} for {date}.");
        }

        said.AddRange(kept.Where(l => l.RemainingStock < wanted.GetValueOrDefault(l.ProductId))
            .Select(l => $"Sorry, someone beat you to some of the {l.Name}. Only {l.Quantity} left for {date}."));
        said.AddRange(day.Items.Where(i => i.IsAtLimit && wanted.ContainsKey(i.Product.Id)).Select(i => PickupScheduleService.AtLimit(i, day.PickupDay.Date)));
        return said.Count == 0 ? null : string.Join(" ", said.Append("Your cart is updated, and you haven't been charged."));
    }

    /// <summary>Paid orders leave the cart even when the customer closed the page before seeing it, so they can't be bought twice.</summary>
    private async Task RemovePaidAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<int> orderIds = cart.OrderIds;
        if (orderIds.Count == 0)
        {
            return;
        }

        List<int> paid = await db.Orders
            .Where(o => orderIds.Contains(o.Id) &&
                        (o.PaymentStatus == PaymentStatuses.Paid || o.PaymentStatus == PaymentStatuses.Refunding || o.PaymentStatus == PaymentStatuses.Refunded))
            .Select(o => o.Id)
            .ToListAsync(cancellationToken);
        paid.ForEach(cart.ClearIfCheckedOutAs);
    }
}
