using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.UI.Infrastructure;

/// <summary>What cancelling an order gives back, for the customer. A free order has no money to give back.</summary>
public static class RefundWords
{
    public const string ToCard = "The money goes back to the card you paid with, usually within 5 to 10 business days.";

    public static string Button(Order order) => order.KeptCents > 0 ? "Cancel & refund" : "Cancel order";

    public static string Ask(Order order) => Join($"Cancel order #{order.Id}?",
        order.KeptCents > 0 ? $"You'll get {Format.Money(order.KeptCents)} back on your card." : null,
        order.IsReward ? "You'll get your reward back too." : null);

    public static string Done(Order order) => Join($"Order #{order.Id} is cancelled.",
        order.TotalCents > 0 ? "Your money goes back to your card, usually within 5 to 10 business days." : null,
        order.IsReward ? "Your reward is ready to use again." : null);

    /// <summary>The heading for a cancelled order. Until Stripe has answered, the money may not have left yet.</summary>
    public static string Title(Order order) => order.PaymentStatus == PaymentStatuses.Refunding ? "Your refund is on its way"
        : order.TotalCents == 0 ? "This order was cancelled" : "This order was refunded";

    /// <summary>For an order that was cancelled earlier.</summary>
    public static string Where(Order order) => order.RefundedBy == StripeRefunds.ByBank ? "Your bank already gave you the money back." : order.TotalCents > 0 ? ToCard : "It was free, so there was nothing to pay back.";

    private static string Join(params string?[] parts) => string.Join(" ", parts.Where(p => p is not null));
}
