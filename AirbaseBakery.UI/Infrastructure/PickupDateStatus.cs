using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>The one thing the owner needs to know about a pickup date, said the same way on every admin page.</summary>
public sealed class PickupDateStatus
{
    public const string Open = "Taking orders";
    public const string Hidden = "Hidden";

    private readonly bool ordersPaused;

    private PickupDateStatus(bool ordersPaused) => this.ordersPaused = ordersPaused;

    public static async Task<PickupDateStatus> LoadAsync(StoreCalendar calendar) => new((await calendar.GetOrderPauseAsync()).IsPaused);

    public (string Text, string Pill) Of(PickupDaySnapshot day) => day switch
    {
        { PickupDay.IsPublished: false } => (Hidden, "status-Draft"),
        { PickupDay.OrdersClosedManually: true } => ("You stopped orders", "status-SoldOut"),
        { IsOrderCutoffPassed: true } => ("Orders closed", "status-Collected"),
        { IsSoldOut: true } => ("Sold out", "status-SoldOut"),
        _ when ordersPaused => ("Orders are paused", "status-SoldOut"),
        _ => (Open, "status-Published")
    };
}
