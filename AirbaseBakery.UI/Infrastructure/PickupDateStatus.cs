using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>The one thing the owner needs to know about a pickup date, said the same way on every admin page.</summary>
public sealed class PickupDateStatus
{
    private readonly HashSet<DateOnly> daysOff;
    private readonly bool ordersPaused;

    private PickupDateStatus(HashSet<DateOnly> daysOff, bool ordersPaused) =>
        (this.daysOff, this.ordersPaused) = (daysOff, ordersPaused);

    public static async Task<PickupDateStatus> LoadAsync(StoreCalendar calendar)
    {
        HashSet<DateOnly> daysOff = [.. await calendar.UpcomingBlockedDatesAsync()];
        (bool paused, _) = await calendar.GetOrderPauseAsync();
        return new PickupDateStatus(daysOff, paused);
    }

    public (string Text, string Pill) Of(PickupDaySnapshot day) => day switch
    {
        { PickupDay.IsPublished: false } => ("Hidden", "status-Draft"),
        { PickupDay.OrdersClosedManually: true } => ("You stopped orders", "status-SoldOut"),
        _ when daysOff.Contains(day.PickupDay.Date) => ("Day off", "status-SoldOut"),
        { IsOrderCutoffPassed: true } => ("Orders closed", "status-Collected"),
        { IsSoldOut: true } => ("Sold out", "status-SoldOut"),
        { IsAtOrderCapacity: true } => ("Full", "status-SoldOut"),
        _ when ordersPaused => ("Orders are paused", "status-SoldOut"),
        _ => ("Taking orders", "status-Published")
    };
}
