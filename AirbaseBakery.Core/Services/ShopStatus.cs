namespace AirbaseBakery.Core.Services;

/// <summary>Whether customers can get into the shop, so nobody is emailed about something they can't order.</summary>
public sealed class ShopStatus(PickupScheduleService schedule, StoreCalendar calendar, StoreConfigReader config)
{
    /// <summary>Why the whole shop is shut, in words that follow "because". Null while it is open.</summary>
    public async Task<string?> WhyClosedAsync(CancellationToken cancellationToken = default) =>
        (await config.GetAsync(cancellationToken)).MaintenanceEnabled ? "the closed sign is up"
        : (await calendar.GetOrderPauseAsync(cancellationToken)).IsPaused ? "orders are paused"
        : null;

    /// <summary>Whether anything at all can be ordered right now.</summary>
    public async Task<bool> IsTakingOrdersAsync(CancellationToken cancellationToken = default) =>
        await WhyClosedAsync(cancellationToken) is null && await schedule.IsTakingOrdersAsync(cancellationToken);

    /// <summary>Why nobody can order for one pickup date, in words that follow "because". Null when they can.</summary>
    public async Task<string?> WhyNotAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        await WhyClosedAsync(cancellationToken) ??
        (await schedule.GetPickupDayAsync(date, cancellationToken: cancellationToken) is { IsOrderable: true } ? null : $"nobody can order for {Format.WeekdayAndDay(date)}");
}
