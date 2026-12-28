using System.Net;
using System.Text;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Buying without an account, and that nobody else can get at a guest's order.</summary>
public class GuestCheckoutTests
{
    private const string Address = "gail@example.com";
    private FakeEmail email = null!;
    private FakeStripe stripe = null!;
    private StoreFactory factory = null!;
    private int roll;

    [SetUp]
    public async Task SetUp()
    {
        email = new FakeEmail();
        stripe = FakeStripe.Accepting();
        factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe, emailDelivery: email);
        roll = await factory.SeedProductAsync("Classic Roll", 400);
    }

    [TearDown]
    public void TearDown()
    {
        factory.Dispose();
        stripe.Dispose();
    }

    [Test]
    public async Task AGuestPaysAndGetsALinkThatWorksInAnyBrowser()
    {
        HttpClient guest = factory.CreateBrowser();
        await OrderAsync(guest);
        (await guest.GetStringAsync("/Checkout?orderId=1")).Should().Contain(Address).And.Contain("Classic Roll");
        await PayAsync();

        Text(await guest.GetStringAsync("/CheckoutResult?orderId=1")).Should()
            .Contain("Thank you for your order!").And.Contain($"emailing it to {Address}").And.NotContain("View my orders");
        EmailMessage confirmation = email.Sent.Single(m => m.To == Address);
        string link = await LinkAsync();
        $"{confirmation.PlainText} {confirmation.Html}".Should().Contain(link.Split('?')[1]);

        HttpClient phone = factory.CreateBrowser();
        Text(await phone.GetStringAsync(link)).Should().Contain("Confirmation code").And.Contain("Gail").And.NotContain("Back to my orders");
        (await phone.GetStringAsync(link.Replace("?", "?handler=Calendar&"))).Should().Contain("BEGIN:VCALENDAR");
    }

    [Test]
    public async Task NobodyElseGetsAtAGuestsOrder()
    {
        await OrderAsync(factory.CreateBrowser());
        await PayAsync();
        HttpClient stranger = factory.CreateBrowser();
        HttpClient sameAddress = factory.CreateBrowser();
        await sameAddress.RegisterAsync(Address); // addresses aren't confirmed, so this proves nothing

        foreach (HttpClient client in new[] { stranger, sameAddress })
        {
            foreach (string page in new[]
                     {
                         "/Orders/Confirmation/1", "/Orders/Confirmation/1?key=wrong", "/Orders/Confirmation/1?key=", "/Checkout?orderId=1",
                         "/CheckoutResult?orderId=1", "/CheckoutResult?handler=Status&orderId=1", "/Orders/Confirmation/1?handler=Calendar"
                     })
            {
                HttpResponseMessage answer = await client.GetAsync(page);
                answer.StatusCode.Should().NotBe(HttpStatusCode.OK, page);
                (await answer.Content.ReadAsStringAsync()).Should().NotContain("Gail");
            }

            await client.PostEmptyFormAsync("/Contact", "/Orders/Confirmation/1?handler=Cancel&key=wrong");
        }

        (await sameAddress.GetStringAsync("/Orders")).Should().NotContain("Order #1");
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync())).PaymentStatus.Should().Be(PaymentStatuses.Paid);
        stripe.RefundIds.Should().BeEmpty();
    }

    [TestCase("guest:gail@example.com")]
    [TestCase("gail@example.com")]
    [TestCase("")]
    public async Task AMadeUpGuestCookieOpensNothing(string cookie)
    {
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(new Order
            {
                CustomerId = "guest:gail@example.com", PickupDate = StoreFactory.OpenPickupDate, PaymentStatus = PaymentStatuses.Paid,
                Items = [new OrderItem { ProductName = "Classic Roll", Quantity = 1, UnitPriceCents = 400, LineTotalCents = 400 }]
            });
            await db.SaveChangesAsync();
        });
        HttpClient client = factory.CreateBrowser();
        client.DefaultRequestHeaders.Add("Cookie", $"abk_guest={cookie}");

        (await client.GetAsync("/Orders/Confirmation/1")).StatusCode.Should().NotBe(HttpStatusCode.OK);
        (await client.GetAsync("/CheckoutResult?orderId=1")).StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task AGuestCancelsWithTheirLinkOnlyWhileThatIsAllowed()
    {
        await OrderAsync(factory.CreateBrowser());
        await PayAsync();
        string link = await LinkAsync();
        HttpClient phone = factory.CreateBrowser();
        string cancel = link.Replace("?", "?handler=Cancel&");

        (await phone.GetStringAsync(link)).Should().NotContain("handler=Cancel").And.Contain("All orders for this pickup date are final.");
        await phone.PostEmptyFormAsync(link, cancel);
        stripe.RefundIds.Should().BeEmpty("this pickup date has no cancelling");

        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.FreeRefundDeadlineDate, StoreFactory.OpenPickupDate)));
        (await phone.GetStringAsync(link)).Should().Contain("handler=Cancel").And.Contain("After that, all orders are final.");
        await phone.PostEmptyFormAsync(link, cancel);
        stripe.RefundIds.Should().ContainSingle();
        Text(await phone.GetStringAsync(link)).Should().Contain("This order was refunded.");
        email.Sent.Count(m => m.To == Address).Should().Be(2, "the confirmation and the refund");
    }

    [Test]
    public async Task OpeningTheLinkSignedInWithTheSameAddressMovesTheOrderToTheAccount()
    {
        await OrderAsync(factory.CreateBrowser());
        await PayAsync();
        string link = await LinkAsync();
        HttpClient other = factory.CreateBrowser();
        await other.RegisterAsync("someone@example.com");
        await other.GetStringAsync(link);
        (await other.GetStringAsync("/Orders")).Should().NotContain("Order #1", "the link may have been forwarded");

        HttpClient gail = factory.CreateBrowser();
        await gail.RegisterAsync(Address);
        Text(await gail.GetStringAsync(link)).Should().Contain("Back to my orders");
        (await gail.GetStringAsync("/Orders")).Should().Contain("Order #1");
        (await factory.CreateBrowser().GetStringAsync(link)).Should().Contain("Confirmation code", "the link in their email still works");
    }

    [Test]
    public async Task SigningInHalfwayThroughCheckoutKeepsTheHeldRolls()
    {
        await factory.WithDbAsync(db => db.PickupDayItems.ExecuteUpdateAsync(s => s.SetProperty(i => i.StockLimit, 2)));
        HttpClient guest = factory.CreateBrowser();
        await OrderAsync(guest);
        (await factory.CreateBrowser().GetStringAsync("/Catalog")).Should().Contain("Sold out", "they are held for the guest");

        await guest.RegisterAsync("account@example.com");
        (await guest.GetAsync("/Checkout?orderId=1")).StatusCode.Should().Be(HttpStatusCode.OK);
        Text(await guest.GetStringAsync("/Cart")).Should().Contain("Classic Roll").And.NotContain("sold out");
        (await guest.CheckoutAsync()).Location().Should().Be("/Checkout?orderId=2");
        (await factory.QueryDbAsync(db => db.Orders.OrderBy(o => o.Id).Select(o => o.PaymentStatus).ToListAsync()))
            .Should().Equal(PaymentStatuses.Expired, PaymentStatuses.Pending);
    }

    [Test]
    public async Task CheckingOutAgainReplacesTheGuestsFirstTryAndForgetsWhoItWas()
    {
        HttpClient guest = factory.CreateBrowser();
        await OrderAsync(guest);
        await OrderAsync(guest, "Gail B", "right@example.com");
        List<Order> orders = await factory.QueryDbAsync(db => db.Orders.OrderBy(o => o.Id).ToListAsync());
        orders.Should().HaveCount(2);
        orders[0].PaymentStatus.Should().Be(PaymentStatuses.Expired);
        orders[0].GuestEmail.Should().BeNull();
        orders[1].GuestEmail.Should().Be("right@example.com");
        orders[1].CustomerId.Should().Be(orders[0].CustomerId);
    }

    [Test]
    public async Task AddingToAPaidOrderAsksForNothingAgain()
    {
        HttpClient guest = factory.CreateBrowser();
        await OrderAsync(guest);
        await PayAsync();
        await guest.AddToCartAsync(roll, 1);

        string cart = Text(await guest.GetStringAsync("/Cart"));
        cart.Should().Contain("1 × ").And.Contain("Already paid").And.Contain("Add to my order").And.Contain("value=\"Gail\"").And.Contain($"value=\"{Address}\"");

        HttpClient stranger = factory.CreateBrowser();
        await stranger.AddToCartAsync(roll, 1);
        Text(await stranger.GetStringAsync("/Cart")).Should().NotContain("Gail").And.NotContain(Address).And.NotContain("Already paid");

        await OrderAsync(guest);
        await PayAsync();
        Text(await guest.GetStringAsync("/CheckoutResult?orderId=2")).Should().Contain("Added to your order!").And.Contain("Order #1");
        email.Sent.Last(m => m.To == Address).PlainText.Should().Contain("added to your order #1");

        string calendar = (await LinkAsync()).Replace("?", "?handler=Calendar&");
        (await guest.GetStringAsync(calendar)).Should().Contain("Order #1: 5× Classic Roll", "the event has both orders");
        string google = (await guest.GetAsync(calendar + "&google=true")).Location()!;
        Uri.UnescapeDataString(google).Should().StartWith("https://calendar.google.com/calendar/render?").And.Contain("Order #1: 5× Classic Roll");
        string key = await factory.QueryDbAsync(db => db.Orders.Where(o => o.Id == 1).Select(o => o.GuestKey!).SingleAsync());
        Uri.UnescapeDataString(google).Should().Contain($"/Orders/Confirmation/1?key={key}", "a guest can open the order from their calendar");
        (await stranger.GetAsync("/Orders/Confirmation/1?handler=Calendar&google=true")).Headers.Location?.OriginalString.Should().NotContain("google.com");
    }

    [TestCase("", Address)]
    [TestCase("Gail", "")]
    [TestCase("Gail", "gail@")]
    [TestCase("Gail", "gail@example.com?bcc=x@example.com")]
    public async Task ANameAndARealAddressAreNeeded(string name, string address)
    {
        HttpClient guest = factory.CreateBrowser();
        await guest.AddToCartAsync(roll, 2);
        (await CheckoutAsync(guest, name, address)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task ACodeForChosenCustomersIsNotForGuestsWhoTypeTheirAddress()
    {
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode
            {
                Code = "GAIL", PercentOff = 50, IsActive = true, IsRestrictedToRecipients = true,
                Recipients = [new PromoCodeRecipient { Email = Address }]
            });
            await db.SaveChangesAsync();
        });
        HttpClient guest = factory.CreateBrowser();
        await OrderAsync(guest); // so they have a guest id
        (await (await CheckoutAsync(guest, "Gail", Address, "GAIL")).Content.ReadAsStringAsync()).Should().Contain("Sign in to use that promo code.");
    }

    [Test]
    public async Task TheOwnerSeesFindsEmailsAndAnswersAGuest()
    {
        await OrderAsync(factory.CreateBrowser());
        await PayAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        foreach (string page in new[] { "/Owner/Orders", "/Owner/Orders?search=gail", "/Owner/Labels?date=2099-01-01", "/Owner/Financials" })
        {
            Text(await owner.GetStringAsync(page)).Should().MatchRegex("(?i)gail", page);
        }

        string link = await LinkAsync();
        HttpResponseMessage ask = await factory.CreateBrowser().PostEmptyFormAsync(link, link.Replace("?", "?handler=Ask&"));
        ask.Location().Should().StartWith("/Messages/");
        Conversation about = await factory.QueryDbAsync(db => db.Conversations.SingleAsync());
        about.CustomerId.Should().BeNull();
        about.Email.Should().Be(Address);
    }

    [Test]
    public async Task ANoteCanBeForSomeOfABakeAllOfItOrTheWholeOrder()
    {
        HttpClient guest = factory.CreateBrowser();
        await guest.AddToCartAsync(roll, 6);
        (await guest.GetStringAsync("/Cart")).Should().Contain("Add a note").And.Contain("2 of them");
        var form = new Dictionary<string, string>
        {
            ["PickupDate"] = "2099-01-01", ["GuestName"] = "Gail", ["GuestEmail"] = Address, ["CustomerNotes"] = "Nut allergy"
        };
        (string Count, string Text)[] typed = [("2", " Icing on the side "), ("", "Extra warm"), ("1", "  "), ("50", "In a bag")];
        for (int i = 0; i < typed.Length; i++)
        {
            (form[$"ItemNotes[{i}].ProductId"], form[$"ItemNotes[{i}].Quantity"], form[$"ItemNotes[{i}].Text"]) = (roll.ToString(), typed[i].Count, typed[i].Text);
        }

        (await guest.PostFormAsync("/Cart", form, "/Cart?handler=Checkout")).Location().Should().StartWith("/Checkout?orderId=");

        Order order = await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync());
        order.Items.Single().Notes.Should().Equal(new ItemNote(2, "Icing on the side"), new ItemNote(6, "Extra warm"), new ItemNote(6, "In a bag"));
        string name = order.Items.Single().ProductName;
        order.AllNotes.Should().Be($"2 of 6 {name}: Icing on the side\n{name}: Extra warm\n{name}: In a bag\nNut allergy");
    }

    private async Task OrderAsync(HttpClient guest, string name = "Gail", string address = Address)
    {
        await guest.AddToCartAsync(roll, 2);
        (await CheckoutAsync(guest, name, address)).Location().Should().StartWith("/Checkout?orderId=");
    }

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient guest, string name, string address, string? promo = null) =>
        guest.PostFormAsync("/Cart", new Dictionary<string, string>
        {
            ["PickupDate"] = "2099-01-01", ["GuestName"] = name, ["GuestEmail"] = address, ["PromoCode"] = promo ?? string.Empty
        }, "/Cart?handler=Checkout");

    private async Task PayAsync()
    {
        FakeStripe.Intent intent = stripe.Intents.Values.Last();
        intent.Status = "succeeded";
        string payload = StripePayloads.PaymentIntentEvent($"evt_paid_{intent.Id}", "payment_intent.succeeded", intent.Id, intent.Amount);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/stripe/webhook") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", FakeStripe.Sign(payload));
        (await factory.CreateBrowser().SendAsync(request)).EnsureSuccessStatusCode();
    }

    private Task<string> LinkAsync() => factory.QueryDbAsync(async db =>
    {
        Order order = await db.Orders.OrderByDescending(o => o.Id).FirstAsync();
        return Order.PassPath(order.Id, order.GuestKey);
    });

    private static string Text(string html) => WebUtility.HtmlDecode(html);
}
