using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>What each side sees between paying and picking up, including when something goes wrong.</summary>
public class OrderJourneyTests
{
    [Test]
    public async Task OneClickMarksTheDayReadyAndNamesAnyoneWhoCouldNotBeTold()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        await SeedAsync(factory, "a@example.com", "b@example.com");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Text(await owner.GetStringAsync("/Owner/Orders")).Should().Contain("All 2 are ready");

        email.Fail = true;
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=DayReady&day=2099-01-01");
        Text(await owner.GetStringAsync("/Owner/Orders?tab=ready")).Should().Contain("2 emails didn't send").And.Contain("doesn't know it's ready yet");
        Text(await owner.GetStringAsync("/Owner")).Should().Contain("customers didn't get their order email");

        email.Fail = false;
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Tell&id=1");
        email.Sent.Should().ContainSingle().Which.To.Should().Be("a@example.com");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync(o => o.ReadyEmailSentAt != null))).Should().Be(1);
    }

    [Test]
    public async Task PickingUpACustomOrderClosesItsRequestAndUndoingReopensIt()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        await factory.WithDbAsync(async db =>
        {
            var request = new CustomRequest { Name = "Gail", Email = "gail@example.com", Status = CustomRequestStatuses.Paid, Description = "Nut allergy" };
            db.CustomRequests.Add(request);
            await db.SaveChangesAsync();
            Order order = Paid("guest:gail@example.com");
            order.IsCustomOrder = true;
            order.CustomRequestId = request.Id;
            request.Order = order;
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Status&id=1&status=Collected");
        (await RequestStatusAsync(factory)).Should().Be(CustomRequestStatuses.Completed);
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Status&id=1&status=Ready");
        (await RequestStatusAsync(factory)).Should().Be(CustomRequestStatuses.Paid);
    }

    [TestCase("requires_payment_method", "Your payment didn't go through")]
    [TestCase("canceled", "This checkout timed out")]
    [TestCase("processing", "Checking your payment")]
    public async Task ThePageAfterPayingSaysWhatReallyHappened(string status, string expected)
    {
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe);
        int roll = await factory.SeedProductAsync("Classic Roll", 400);
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("mine@example.com");
        await customer.AddToCartAsync(roll, 2);
        await customer.CheckoutAsync();
        stripe.Intents.Values.Single().Status = status;

        Text(await customer.GetStringAsync("/CheckoutResult?orderId=1")).Should().Contain(expected);
        string cart = Text(await customer.GetStringAsync("/Cart"));
        if (status == "processing")
        {
            cart.Should().Contain("Your cart is empty", "it is being paid for, so it must not be bought twice");
        }
        else
        {
            cart.Should().Contain("Classic Roll");
        }
    }

    [Test]
    public async Task ALateStripeMessageDoesNotKeepTheCustomerWaiting()
    {
        const string status = "/CheckoutResult?handler=Status&orderId=1";
        var stripe = FakeStripe.Accepting();
        // A real file, so two requests can use it at the same time.
        string folder = Directory.CreateTempSubdirectory("airbase-late-").FullName;
        using var cleanup = new Deferred(() => Directory.Delete(folder, true));
        using var factory = new StoreFactory(FakeStripe.Settings(), Path.Combine(folder, "store.db"), stripe);
        int roll = await factory.SeedProductAsync("Classic Roll", 400);
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("mine@example.com");
        await customer.AddToCartAsync(roll, 2);
        await customer.CheckoutAsync();
        var intent = stripe.Intents.Values.Single();

        (await customer.GetStringAsync(status + "&ask=true")).Should().Contain("\"paid\":false", "Stripe says it isn't paid");
        intent.Status = "succeeded";
        (await customer.GetStringAsync(status)).Should().Contain("\"paid\":false", "only Stripe's word counts");
        HttpClient stranger = factory.CreateBrowser();
        await stranger.RegisterAsync("other@example.com");
        (await stranger.GetAsync(status + "&ask=true")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // The site asks at the very moment Stripe's own message comes in.
        string payload = StripePayloads.PaymentIntentEvent("evt_late", "payment_intent.succeeded", intent.Id, intent.Amount);
        var message = new HttpRequestMessage(HttpMethod.Post, "/api/stripe/webhook") { Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json") };
        message.Headers.Add("Stripe-Signature", FakeStripe.Sign(payload));
        Task<HttpResponseMessage> hook = factory.CreateBrowser().SendAsync(message);
        (await customer.GetStringAsync(status + "&ask=true")).Should().Contain("\"paid\":true");
        (await hook).StatusCode.Should().Be(HttpStatusCode.OK);

        Text(await customer.GetStringAsync("/CheckoutResult?orderId=1")).Should().Contain("Thank you for your order!");
        Order order = await factory.QueryDbAsync(db => db.Orders.SingleAsync());
        order.PaymentStatus.Should().Be(PaymentStatuses.Paid);
        order.PaidAt.Should().NotBeNull();
    }

    [Test]
    public async Task CheckingOutAgainWhileAPaymentIsGoingThroughDoesNotMakeASecondOrder()
    {
        var stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe);
        int roll = await factory.SeedProductAsync("Classic Roll", 400);
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("mine@example.com");
        await customer.AddToCartAsync(roll, 2);
        await customer.CheckoutAsync();
        stripe.Intents.Values.Single().Status = "succeeded";

        (await customer.CheckoutAsync()).Location().Should().Be("/CheckoutResult?orderId=1");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(1);
    }

    [Test]
    public async Task ACartMovedToAnotherDaySaysSo()
    {
        using var factory = new StoreFactory();
        int roll = await factory.SeedProductAsync("Classic Roll", 400);
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(new PickupDay
            {
                Date = StoreFactory.OpenPickupDate.AddDays(7), IsPublished = true, Items = [new PickupDayItem { ProductId = roll }]
            });
            await db.SaveChangesAsync();
        });
        HttpClient guest = factory.CreateBrowser();
        await guest.AddToCartAsync(roll, 2);
        await factory.WithDbAsync(db => db.PickupDays.Where(d => d.Date == StoreFactory.OpenPickupDate)
            .ExecuteUpdateAsync(d => d.SetProperty(x => x.OrdersClosedManually, true)));

        await guest.GetStringAsync("/About");
        Text(await guest.GetStringAsync("/Cart")).Should().Contain("those bakes moved to");
        Text(await guest.GetStringAsync("/Cart")).Should().NotContain("those bakes moved to", "it is said once");
    }

    [Test]
    public async Task ATypedIdeaBecomesARequestAndTheCustomerGetsALinkToAddToIt()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        HttpClient guest = factory.CreateBrowser();
        using HttpResponseMessage sent = await guest.PostFormAsync("/CustomRequest", new Dictionary<string, string>
        {
            ["Input.RequestType"] = CustomRequestTypes.CatalogRequest, ["Input.Name"] = "Gail", ["Input.Email"] = "gail@example.com",
            ["Input.Description"] = "Lavender rolls please"
        });

        string token = await factory.QueryDbAsync(db => db.Conversations.Select(c => c.Token).SingleAsync());
        sent.Location().Should().Contain(token);
        email.Sent.Should().Contain(m => m.To == "gail@example.com" && m.PlainText.Contains("/Messages/" + token));
        (await factory.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(1);
    }

    private static Order Paid(string customerId) => new()
    {
        CustomerId = customerId, PaymentStatus = PaymentStatuses.Paid, PickupDate = StoreFactory.OpenPickupDate,
        CreatedAt = DateTimeOffset.UtcNow, CustomerConfirmationSentAt = DateTimeOffset.UtcNow,
        Items = [new OrderItem { ProductName = "Classic Roll", Quantity = 2, UnitPriceCents = 400 }]
    };

    private static async Task SeedAsync(StoreFactory factory, params string[] emails)
    {
        foreach (string email in emails)
        {
            await factory.CreateBrowser().RegisterAsync(email);
            await factory.WithDbAsync(async db =>
            {
                db.Orders.Add(Paid(await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync()));
                await db.SaveChangesAsync();
            });
        }
    }

    private static Task<string> RequestStatusAsync(StoreFactory factory) =>
        factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.Status).SingleAsync());

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    private sealed class Deferred(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
