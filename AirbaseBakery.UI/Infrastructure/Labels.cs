using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Plain words for the statuses saved with an order.</summary>
public static class Labels
{
    public static string Payment(string status) => status == PaymentStatuses.Pending ? "Not paid yet" : status;

    public static string Progress(string status) => status switch
    {
        FulfillmentStatuses.Pending => "To make",
        FulfillmentStatuses.Collected => "Picked up",
        _ => status
    };
}
