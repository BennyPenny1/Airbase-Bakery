using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;

namespace AirbaseBakery.Tests.Unit;

/// <summary>The owner can change the friendly words of the emails that go out by themselves, and never the facts.</summary>
public class AutomaticEmailTests
{
    private static readonly PickupPlace Place = new("9:00 AM – 11:00 AM", "The gate", "Look for the blue car", "Cancel by April 2 for a full refund.");

    private static Order Sample(int price = 425) => new()
    {
        Id = 12, PickupDate = new DateOnly(2030, 4, 5), Items = [new OrderItem { ProductName = "Roll", UnitPriceCents = price, Quantity = 2 }]
    };

    private static EmailMessage Write(string key, EmailLook look, int price = 425)
    {
        Order order = Sample(price);
        var request = new CustomRequest { Name = "Jordan Park", Email = "a@example.com", RequestType = CustomRequestTypes.CustomDate, PaymentCutoffDate = new DateOnly(2030, 4, 1) };
        return key switch
        {
            "order-confirmed" => CustomerEmails.OrderConfirmed(order, "a@example.com", "Jordan Park", "ABC-123", "https://shop.example/pass", Place, look, "8 points"),
            "reminder" => CustomerEmails.PickupReminder(order, "a@example.com", "Jordan Park", 2, "https://shop.example/pass", "https://shop.example/settings", Place, look),
            "pickup-changed" => CustomerEmails.PickupChanged(order, "a@example.com", "Jordan Park", Place, look),
            "message" => CustomerEmails.MessageForCustomer(new Conversation { Name = "Jordan Park", Email = "a@example.com", Topic = "Order #12 {{Order}}" }, "Her message", "https://shop.example/m", look),
            "request-received" => CustomerEmails.RequestReceived("a@example.com", "https://shop.example/m", look),
            "custom-approved" => CustomerEmails.CustomOrderApproved(request, order, "https://shop.example/pay", Place, look),
            "custom-declined" => CustomerEmails.CustomOrderDeclined(request, "https://shop.example/Catalog", look),
            "refund" => CustomerEmails.Refunded(order, 500, "a@example.com", "Jordan Park", look),
            "cancelled-free" => CustomerEmails.Refunded(Sample(0), 0, "a@example.com", "Jordan Park", look),
            "cancelled" => CustomerEmails.Refunded(order, 0, "a@example.com", "Jordan Park", look),
            "refund-refused" => CustomerEmails.RefundRefused(order, "a@example.com", "Jordan Park", look),
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, null)
        };
    }

    private static EmailLook Look(params EmailWords[] words) => new(null, SitePalette.Default, "Tagline") { Words = words };

    [TestCase("order-confirmed", "Order #12 is confirmed", "Thank you for your order!", "Friday,", "Roll", "$8.50", "ABC-123", "Cancel by April 2", "8 points")]
    [TestCase("reminder", "Your pickup is on Friday", "Here&#39;s what you need for order #12.", "Friday,", "The gate", "Roll", "Show my confirmation code", "Change when I remind you")]
    [TestCase("pickup-changed", "Your pickup details have changed", "Here are the new ones.", "New pickup details for order #12", "The gate", "blue car")]
    [TestCase("message", "You have a message", "I wrote to you about: Order #12 {{Order}}", "Her message", "Read and reply")]
    [TestCase("request-received", "Request received", "Thank you!", "Nothing is booked or charged yet.", "email you a price or a question")]
    [TestCase("custom-approved", "Your request is approved", "Great news — your private pickup request has been approved!", "$8.50", "April 1", "If it isn&#39;t paid by then, it cancels by itself.")]
    [TestCase("custom-declined", "About your request", "Thank you so much for reaching out!", "I can&#39;t make this one.")]
    [TestCase("refund", "Your refund is on its way", "Hi Jordan,", "5–10 business days", "$5.00", "Order #12")]
    [TestCase("cancelled-free", "Your order is cancelled", "Hi Jordan,", "It was free, so there is nothing to pay back.", "Cancelled order #12")]
    [TestCase("cancelled", "Your order is cancelled", "Hi Jordan,", "Your bank already gave you the money back.", "Cancelled order #12")]
    [TestCase("refund-refused", "Your refund didn&#39;t go through", "I know about it and will sort it out with you.", "You cancelled order #12. Nothing has been sent back to your card yet", "Order #12")]
    public void HerWordsReplaceOnlyTheFriendlyOnes(string key, string usualHeading, string usualLine, params string[] facts)
    {
        AutomaticEmail email = AutomaticEmails.Find(key)!;
        EmailMessage usual = Write(key, Look());
        EmailMessage own = Write(key, Look(new EmailWords { EmailKey = key, Headline = "Big <news>", Body = "So glad\nto <b>bake</b>", Ending = "See you & yours" }));

        // The dashes and quotes the site writes are encoded in an email, so the facts are looked for as they arrive.
        string before = usual.Html!.Replace("&#8212;", "—").Replace("&#8211;", "–"), after = own.Html!.Replace("&#8212;", "—").Replace("&#8211;", "–");
        before.Should().Contain($">{usualHeading}</h1>").And.Contain(usualLine).And.ContainAll(facts);
        after.Should().Contain(">Big &lt;news&gt;</h1>").And.Contain("So glad<br/>to &lt;b&gt;bake&lt;/b&gt;").And.Contain("See you &amp; yours</p>").And.ContainAll(facts).And
            .NotContain($">{usualHeading}</h1>").And.NotContain("<b>bake");
        own.PlainText.Should().Contain("So glad\nto <b>bake</b>").And.Contain("See you & yours");
        own.Subject.Should().Be(usual.Subject);
        (email.Ending is null || !own.PlainText.Contains(email.Ending)).Should().BeTrue();
    }

    [Test]
    public void EveryEmailSheCanChangeHasASampleAndFillsInItsOwnParts()
    {
        EmailSamples.All.Take(AutomaticEmails.All.Count).Select(s => s.Key).Should().BeEquivalentTo(AutomaticEmails.All.Select(e => e.Key), "they come first in the list");
        foreach (AutomaticEmail email in AutomaticEmails.All)
        {
            foreach (string? words in new[] { email.Headline, email.Body, email.Ending })
            {
                AutomaticEmails.UnknownPart(email.Parts, words).Should().BeNull();
            }

            string all = string.Join(" ", email.Parts.Select(p => $"{{{{{p}}}}}"));
            Write(email.Key, Look(new EmailWords { EmailKey = email.Key, Body = $"Start {all} end" })).Html!.Replace("Order #12 {{Order}}", "").Should().NotContain("{{").And.Contain("Start ");
        }

        AutomaticEmails.UnknownPart(AutomaticEmails.Refunded.Parts, "Order {{order}} of {{ Name }}").Should().Be("{{ Name }}");
    }

    [Test]
    public void AFreeOrderStillSaysItIsFreeAndAGreetingOfHerOwnIsTheOnlyOne()
    {
        EmailMessage mail = Write("order-confirmed", Look(new EmailWords { EmailKey = "order-confirmed", Body = "Hey you!" }), price: 0);

        mail.Html.Should().Contain("there was nothing to pay").And.Contain(">Hey you!</p>").And.NotContain("Hi Jordan");
    }

    private static PhoneNotice? Notice(string key, EmailLook look)
    {
        Order order = Sample();
        return key switch
        {
            "order-confirmed" => CustomerNotices.Confirmed(order, look),
            "reminder" => CustomerNotices.Reminder(order, 2, look),
            "pickup-changed" => CustomerNotices.PickupChanged(order.PickupDate, look),
            "message" => CustomerNotices.Message(new Conversation { Topic = "Order #12", Token = "t" }, "Bring boxes", look),
            "custom-approved" => CustomerNotices.Approved(new CustomRequest(), order.PickupDate, "/pay", look),
            "custom-declined" => CustomerNotices.Declined(look),
            "refund" => CustomerNotices.Refunded(order, 500, look),
            "cancelled-free" => CustomerNotices.Refunded(Sample(0), 0, look),
            "cancelled" => CustomerNotices.Refunded(order, 0, look),
            "refund-refused" => CustomerNotices.RefundRefused(order, look),
            _ => null
        };
    }

    [Test]
    public void HerPhoneWordsAreFilledInAndOpenTheSamePage()
    {
        foreach (AutomaticEmail email in AutomaticEmails.All)
        {
            PhoneNotice? usual = Notice(email.Key, Look());
            (usual is null).Should().Be(email.PhoneTitle is null, email.Key);
            if (usual is null)
            {
                continue;
            }

            AutomaticEmails.UnknownPart(email.PhoneParts, email.PhoneTitle).Should().BeNull();
            AutomaticEmails.UnknownPart(email.PhoneParts, email.PhoneText).Should().BeNull();
            string all = string.Join(" ", email.PhoneParts.Select(p => $"{{{{{p}}}}}"));
            PhoneNotice own = Notice(email.Key, Look(new EmailWords { EmailKey = email.Key, PhoneTitle = $"Hey {all}", PhoneText = $"So {all}" }))!;

            own.Title.Should().StartWith("Hey").And.NotContain("{{");
            own.Body.Should().StartWith(email.Key == "message" ? "Bring boxes" : "So").And.NotContain("{{");
            (own.Path, own.Tag).Should().Be((usual.Path, usual.Tag));
        }

        Notice("refund", Look(new EmailWords { EmailKey = "refund", PhoneText = "{{amount}} for #{{Order}}" }))!.Body.Should().Be("$5.00 for #12");
        PhoneNotices.AsShown(Notice("custom-approved", Look(new EmailWords { EmailKey = "custom-approved", PhoneText = string.Concat(Enumerable.Repeat("{{Pickup}} ", 12)) }))!).Body
            .Length.Should().BeInRange(150, PhoneNoticeLimits.Text, "it is cut after the parts are filled in");
    }

    [Test]
    public void AFreeOrderAndOneTheBankPaidBackEachHaveTheirOwnWords()
    {
        EmailLook look = Look(
            new EmailWords { EmailKey = "cancelled-free", Headline = "Free one", PhoneTitle = "Free one", PhoneText = "Nothing owed" },
            new EmailWords { EmailKey = "cancelled", Headline = "Bank one", PhoneTitle = "Bank one" });

        Write("cancelled-free", look).Html.Should().Contain(">Free one</h1>").And.Contain("It was free");
        Write("cancelled", look).Html.Should().Contain(">Bank one</h1>").And.Contain("Your bank already gave you the money back.");
        (Notice("cancelled-free", look)!.Title, Notice("cancelled-free", look)!.Body).Should().Be(("Free one", "Nothing owed"));
        (Notice("cancelled", look)!.Title, Notice("cancelled", look)!.Body).Should().Be(("Bank one", "Your bank already gave you the money back for order #12."));
        Notice("refund", look)!.Title.Should().Be("Your refund is on its way");
    }

    [Test]
    public void APrivatePickupSheMadeDoesNotTakeTheWordsOfAnApprovedRequest()
    {
        EmailLook look = Look(new EmailWords { EmailKey = "custom-approved", PhoneTitle = "Approved!", PhoneText = "Pay up" });

        PhoneNotice notice = CustomerNotices.Approved(new CustomRequest { MadeByOwner = true }, new DateOnly(2030, 4, 5), "/pay", look);

        (notice.Title, notice.Body).Should().Be((PrivatePickupInvite.Headline, "Pickup Friday, April 5. Tap to see it and pay."));
    }
}
