namespace AirbaseBakery.Core.Services;

/// <summary>One kind of news the site has for the owner.</summary>
/// <param name="StartsOn">Whether it is sent before the owner has chosen anything.</param>
/// <param name="AlwaysEmailed">Money is at stake and there may be a deadline, so the email can't be turned off.</param>
public sealed record OwnerNotice(string Key, string When, string What, bool StartsOn = true, bool AlwaysEmailed = false);

/// <summary>Everything the owner can hear about, in the order the Notifications page lists it.</summary>
public static class OwnerNotices
{
    /// <summary>
    /// With this many messages or requests unanswered, new ones stop sending news, so someone flooding a form can't use it to
    /// write to strangers or use up the day's email. The owner is told once that this has happened.
    /// </summary>
    public const int MostWaiting = 25;

    public static readonly OwnerNotice Message = new("message", "Someone sends you a message", "Once, then no more about that conversation until you reply.");
    public static readonly OwnerNotice Request = new("request", "Someone asks for something", "Custom bakes and private pickups.");
    public static readonly OwnerNotice Review = new("review", "Someone leaves a review", "It isn't on your site until you approve it.");
    public static readonly OwnerNotice Order = new("order", "Someone places an order", "Every normal order, as it is paid.", StartsOn: false);
    public static readonly OwnerNotice CustomPaid = new("custom-paid", "A request is paid", "What to bake and when they pick it up.");
    public static readonly OwnerNotice CustomLost = new("custom-lost", "A request falls through", "They said no to the price, or didn't pay in time.");
    public static readonly OwnerNotice Cancelled = new("cancelled", "A customer cancels their order", "What not to bake. Their money goes back by itself.");
    public static readonly OwnerNotice Closed = new("closed", "Orders close for a pickup date", "The final count of what to bake.");
    public static readonly OwnerNotice Payment = new("payment", "Something is wrong with a payment", "A refund that failed, or a bank asking for money back.", AlwaysEmailed: true);

    public static readonly IReadOnlyList<OwnerNotice> All = [Message, Request, Review, Order, CustomPaid, CustomLost, Cancelled, Closed, Payment];
}
