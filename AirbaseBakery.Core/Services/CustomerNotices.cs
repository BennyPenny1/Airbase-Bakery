using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;

namespace AirbaseBakery.Core.Services;

/// <summary>
/// What a customer's phone shows about their own order or request. The words are in <see cref="AutomaticEmails"/>, and hers
/// where she wrote some; this fills them in and says which page opens.
/// </summary>
public static class CustomerNotices
{
    public static PhoneNotice Confirmed(Order order, EmailLook look) =>
        look.Notice(AutomaticEmails.Confirmed, Order.PassPath(order.Id, null), $"confirmed-{order.Id}", OrderPart(order), Pickup(order.PickupDate));

    public static PhoneNotice Reminder(Order order, int daysBefore, EmailLook look) => look.Notice(
        AutomaticEmails.Reminder, Order.PassPath(order.Id, null), $"reminder-{order.Id}",
        ("When", CustomerEmails.WhenIsIt(order, daysBefore)), OrderPart(order), Pickup(order.PickupDate));

    /// <summary>One for everyone still to collect that day, so it can't name an order.</summary>
    public static PhoneNotice PickupChanged(DateOnly date, EmailLook look) =>
        look.Notice(AutomaticEmails.PickupChanged, "/Orders", $"pickup-{date:yyyy-MM-dd}", Pickup(date));

    /// <summary>Shows the message itself. Only the title is hers to change.</summary>
    public static PhoneNotice Message(Conversation conversation, string body, EmailLook look) =>
        look.Notice(AutomaticEmails.Message, $"/Messages/{conversation.Token}", null, ("Topic", conversation.Topic)) with { Body = body };

    /// <summary>A price to pay. A private pickup the owner made has its own words, written with it.</summary>
    public static PhoneNotice Approved(CustomRequest request, DateOnly pickup, string path, EmailLook look)
    {
        PhoneNotice usual = (request.MadeByOwner ? look with { Words = [] } : look).Notice(AutomaticEmails.RequestApproved, path, null, Pickup(pickup));
        return usual with
        {
            Title = request.PhoneTitle ?? (request.MadeByOwner ? request.EmailHeadline ?? PrivatePickupInvite.Headline : usual.Title),
            Body = request.PhoneText ?? usual.Body
        };
    }

    public static PhoneNotice Declined(EmailLook look) => look.Notice(AutomaticEmails.RequestDeclined, "/Messages", null);

    /// <param name="sentBack">In cents.</param>
    public static PhoneNotice Refunded(Order order, long sentBack, EmailLook look) => look.Notice(
        AutomaticEmails.AboutCancelling(order, sentBack), Order.PassPath(order.Id, null), $"refund-{order.Id}", OrderPart(order), ("Amount", Format.Money(sentBack)));

    public static PhoneNotice RefundRefused(Order order, EmailLook look) =>
        look.Notice(AutomaticEmails.RefundRefused, Order.PassPath(order.Id, null), null, OrderPart(order));

    private static (string, string) OrderPart(Order order) => ("Order", $"{order.Id}");

    private static (string, string) Pickup(DateOnly date) => ("Pickup", Format.WeekdayAndDay(date));
}
