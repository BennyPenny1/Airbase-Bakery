using System.Security.Claims;
using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

public sealed record LiveCartState(
    CartSummary Summary,
    DateOnly? EffectivePickupDate,
    List<PickupDaySnapshot> UpcomingPickups,
    PickupDaySnapshot? SelectedPickupDay,
    bool WasPruned);

/// <summary>
/// Single source of truth for the live shopping cart across the top bar badge, Catalog, and Cart page.
/// Validates cookie items against active products / open pickup dates and automatically prunes stale entries
/// so the displayed cart count can never get out of sync with what is actually orderable.
/// </summary>
public sealed class LiveCartService(
    CartCookie cartCookie,
    CartPricing pricing,
    PickupScheduleService schedule,
    IHttpContextAccessor http)
{
    private LiveCartState? cached;

    public async Task<int> GetItemCountAsync(CancellationToken cancellationToken = default) =>
        (await GetAsync(includeScheduleIfEmpty: false, cancellationToken: cancellationToken)).Summary.ItemCount;

    public Task<LiveCartState> GetAsync(
        DateOnly? requestedPickupDate = null,
        bool includeScheduleIfEmpty = true,
        CancellationToken cancellationToken = default)
    {
        if (cached is not null && requestedPickupDate is null && (!includeScheduleIfEmpty || cached.UpcomingPickups.Count > 0))
        {
            return Task.FromResult(cached);
        }

        return LoadAsync(requestedPickupDate, includeScheduleIfEmpty, cancellationToken);
    }

    private async Task<LiveCartState> LoadAsync(
        DateOnly? requestedPickupDate,
        bool includeScheduleIfEmpty,
        CancellationToken cancellationToken)
    {
        string? customerId = http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        schedule.CurrentCustomerId = customerId;
        pricing.CurrentCustomerId = customerId;
        IReadOnlyDictionary<int, int> rawItems = cartCookie.Read();
        if (rawItems.Count == 0)
        {
            List<PickupDaySnapshot> emptyUpcoming = includeScheduleIfEmpty
                ? await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false, cancellationToken)
                : [];
            PickupDaySnapshot? selectedEmpty = includeScheduleIfEmpty
                ? (requestedPickupDate is { } reqDate
                    ? emptyUpcoming.FirstOrDefault(d => d.PickupDay.Date == reqDate && !d.IsOrderCutoffPassed)
                    : null) ?? emptyUpcoming.FirstOrDefault(d => d.IsOrderable)
                : null;

            if (cartCookie.PickupDate is not null)
            {
                cartCookie.Sync(null, new Dictionary<int, int>());
            }

            var emptyState = new LiveCartState(
                new CartSummary([], []),
                selectedEmpty?.PickupDay.Date,
                emptyUpcoming,
                selectedEmpty,
                WasPruned: false);
            cached = emptyState;
            return emptyState;
        }

        List<PickupDaySnapshot> upcoming = [];
        PickupDaySnapshot? selectedDay = null;
        DateOnly? effectiveDate = null;
        CartSummary summary;
        bool wasPruned = false;

        upcoming = await schedule.GetUpcomingPickupDaysAsync(includeUnpublished: false, cancellationToken);
        DateOnly? cookieDate = requestedPickupDate ?? cartCookie.PickupDate;
        if (cookieDate is { } target)
        {
            selectedDay = upcoming.FirstOrDefault(d => d.PickupDay.Date == target && !d.IsOrderCutoffPassed && !d.IsAtOrderCapacity);
        }

        selectedDay ??= upcoming.FirstOrDefault(d => d.IsOrderable);

        if (selectedDay is null)
        {
            // No open pickup dates remain; prune stale items completely so bag count is 0.
            var droppedIds = rawItems.Keys.ToList();
            cartCookie.Sync(null, new Dictionary<int, int>(), "Ordering closed for the day you picked, so your cart was emptied.");
            summary = new CartSummary([], droppedIds);
            wasPruned = droppedIds.Count > 0;
        }
        else
        {
            effectiveDate = selectedDay.PickupDay.Date;
            summary = await pricing.PriceAsync(rawItems, effectiveDate, cancellationToken);
            if (summary.IsEmpty)
            {
                cartCookie.Sync(null, new Dictionary<int, int>(), $"Sorry, the rolls in your cart are gone for {Format.Date(effectiveDate.Value)}.");
                wasPruned = true;
            }
            else
            {
                Dictionary<int, int> syncedItems = summary.Lines.ToDictionary(l => l.ProductId, l => l.Quantity);
                bool qtyChanged = syncedItems.Count != rawItems.Count ||
                                  syncedItems.Any(kv => rawItems.GetValueOrDefault(kv.Key) != kv.Value);
                bool dateChanged = cartCookie.PickupDate != effectiveDate;
                if (summary.UnavailableProductIds.Count > 0 || qtyChanged || dateChanged)
                {
                    string? moved = cookieDate is { } wanted && wanted != effectiveDate
                        ? $"Ordering closed for {Format.Date(wanted)}, so your cart moved to {Format.Date(effectiveDate.Value)}."
                        : null;
                    string? fewer = summary.UnavailableProductIds.Count > 0 || qtyChanged
                        ? "Some rolls sold out, so your cart has fewer than you picked."
                        : null;
                    string notice = string.Join(" ", new[] { moved, fewer }.OfType<string>());
                    cartCookie.Sync(effectiveDate, syncedItems, notice.Length > 0 ? notice : null);
                    wasPruned = summary.UnavailableProductIds.Count > 0 || qtyChanged;
                }
            }
        }

        var result = new LiveCartState(summary, effectiveDate, upcoming, selectedDay, wasPruned);
        cached = result;
        return result;
    }
}
