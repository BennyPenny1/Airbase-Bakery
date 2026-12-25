using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>Plain words for the statuses saved with an order.</summary>
public static class Labels
{
    public static string Payment(string status) => status switch
    {
        PaymentStatuses.Pending => "Not paid yet",
        PaymentStatuses.Refunding => "Refund on its way",
        PaymentStatuses.Expired => "Not paid, cancelled",
        PaymentStatuses.Failed => "Payment didn't work",
        _ => status
    };

    public static string Progress(string status) => status switch
    {
        FulfillmentStatuses.Pending => "To make",
        FulfillmentStatuses.Collected => "Picked up",
        FulfillmentStatuses.NoShow => "Didn't show up",
        _ => status
    };
}
