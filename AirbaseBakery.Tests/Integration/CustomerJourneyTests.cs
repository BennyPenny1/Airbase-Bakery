using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>The customer's own steps: the cart never loses or charges for something behind their back.</summary>
public class CustomerJourneyTests
{
    private static readonly DateOnly NextDate = StoreFactory.OpenPickupDate.AddDays(7);

    [Test]
    public async Task LookingAtAnOldPaidOrderLeavesTheNewCartAlone()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        int roll = await factory.SeedProductAsync("Classic Roll", 400);
        HttpClient customer = await CheckedOutAsync(factory, roll);
        await MarkPaidAsync(factory);
        Text(await customer.GetStringAsync("/CheckoutResult?orderId=1")).Should().Contain("Thank you for your order!");
        Text(await customer.GetStringAsync("/Cart")).Should().Contain("Your cart is empty");

        await customer.AddToCartAsync(roll, 3);
        await customer.GetStringAsync("/CheckoutResult?orderId=1");
        await customer.GetAsync("/CheckoutResult");
        Text(await customer.GetStringAsync("/Cart")).Should().Contain("Classic Roll");
    }

    [Test]
    public async Task APaidCartIsEmptiedEvenWhenTheThankYouPageWasNeverOpened()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        HttpClient customer = await CheckedOutAsync(factory, await factory.SeedProductAsync("Classic Roll", 400));
        await MarkPaidAsync(factory);

        Text(await customer.GetStringAsync("/Cart")).Should().Contain("Your cart is empty");
    }

    [Test]
    public async Task ChangingTheDateNeverDropsRollsFromTheCart()
    {
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic Roll", 400);
        int maple = await factory.SeedProductAsync("Maple Roll", 500);
        await AddNextDateAsync(factory, classic);
        HttpClient guest = factory.CreateBrowser();
        await guest.AddToCartAsync(classic, 2);
        Text(await guest.GetStringAsync("/Cart")).Should().Contain("value=\"2099-01-08\"");

        await guest.AddToCartAsync(maple, 2);
        Text(await guest.GetStringAsync("/Cart")).Should().NotContain("value=\"2099-01-08\"", "the maple rolls aren't on that date");
        await ChangeDateAsync(guest);
        Text(await guest.GetStringAsync("/Cart")).Should().Contain("Maple Roll").And.Contain("the date wasn't changed");
    }

    [Test]
    public async Task ChangingTheDateWorksWhenEverythingIsAvailable()
    {
        using var factory = new StoreFactory();
        int classic = await factory.SeedProductAsync("Classic Roll", 400);
        await AddNextDateAsync(factory, classic);
        HttpClient guest = factory.CreateBrowser();
        await guest.AddToCartAsync(classic, 2);

        await ChangeDateAsync(guest);
        Text(await guest.GetStringAsync("/Cart")).Should().MatchRegex("<input[^>]*name=\"PickupDate\"[^>]*value=\"2099-01-08\"|<input[^>]*value=\"2099-01-08\"[^>]*name=\"PickupDate\"");
    }

    [Test]
    public async Task ACartThatChangedAfterItWasLastSeenIsShownAgainBeforePaying()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        int roll = await factory.SeedProductAsync("Classic Roll", 400);
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("mine@example.com");
        await customer.AddToCartAsync(roll, 5);
        string token = await customer.TokenAsync("/Cart");
        await LimitStockAsync(factory, 2);
        await customer.GetStringAsync("/About"); // another tab notices first

        using HttpResponseMessage response = await customer.PostAsync("/Cart?handler=Checkout", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["PickupDate"] = "2099-01-01", ["__RequestVerificationToken"] = token }));

        Text(await response.Content.ReadAsStringAsync()).Should().Contain("Please check it before continuing");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task AskingForTooManyDoesNotSayTheySoldOut()
    {
        using var factory = new StoreFactory();
        int roll = await factory.SeedProductAsync("Classic Roll", 400);
        await factory.WithDbAsync(db => db.PickupDayItems.ExecuteUpdateAsync(i => i.SetProperty(x => x.MaxPerOrder, 6)));
        HttpClient guest = factory.CreateBrowser();
        await guest.AddToCartAsync(roll, 6);
        await guest.PostFormAsync("/Cart", new Dictionary<string, string> { ["pickupDate"] = "2099-01-01", ["productId"] = roll.ToString(), ["quantity"] = "20" }, "/Cart?handler=Update");
        Text(await guest.GetStringAsync("/Cart")).Should().Contain("fit the limit").And.NotContain("sold out");

        await guest.AddToCartAsync(roll, 1);
        Text(await guest.GetStringAsync("/Cart")).Should().Contain("You already have all the Classic Roll");
    }

    [Test]
    public async Task APromoCodeShowsWhatItTakesOffBeforeCheckout()
    {
        using var factory = new StoreFactory();
        int roll = await factory.SeedProductAsync("Classic Roll", 400);
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode { Code = "SAVE25", PercentOff = 25 });
            db.PromoCodes.Add(new PromoCode { Code = "FRIENDS", PercentOff = 50, IsRestrictedToRecipients = true });
            await db.SaveChangesAsync();
        });
        HttpClient guest = factory.CreateBrowser();
        await guest.AddToCartAsync(roll, 5);

        (await ApplyAsync("save25")).Should().Contain("−$5.00").And.Contain("$15.00");
        (await ApplyAsync("NOPE")).Should().Contain("That promo code is not valid").And.Contain("$20.00");
        (await ApplyAsync("FRIENDS")).Should().Contain("Sign in to use that promo code");
        (await ApplyAsync("")).Should().Contain("Enter a code first");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(0);

        async Task<string> ApplyAsync(string code)
        {
            using HttpResponseMessage page = await guest.PostFormAsync(
                "/Cart", new Dictionary<string, string> { ["PickupDate"] = "2099-01-01", ["PromoCode"] = code }, "/Cart?handler=Promo");
            page.StatusCode.Should().Be(HttpStatusCode.Redirect, "the Back button must not ask to send a form again");
            return Text(await guest.GetStringAsync("/Cart"));
        }
    }

    [TestCase("x@y")]
    [TestCase("zed@example")]
    public async Task AlertsNeedAnAddressMailCanReach(string address)
    {
        using var factory = new StoreFactory();
        HttpClient guest = factory.CreateBrowser();

        using HttpResponseMessage page = await guest.PostFormAsync(
            "/Catalog", new Dictionary<string, string> { ["NotifyEmail"] = address }, "/Catalog?handler=Subscribe");

        Text(await page.Content.ReadAsStringAsync()).Should().Contain("Enter a full email address");
    }

    [Test]
    public async Task RollsHeldByTheirOwnCheckoutCanStillBeAddedTo()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        int roll = await factory.SeedProductAsync("Classic Roll", 400);
        await LimitStockAsync(factory, 3);
        HttpClient customer = await CheckedOutAsync(factory, roll);

        await customer.AddToCartAsync(roll, 1);
        Text(await customer.GetStringAsync("/Cart")).Should().Contain("Added 1 × Classic Roll").And.Contain("value=\"3\"");
    }

    [Test]
    public async Task ARefundedOrderHasNoPickupAndSaysWhenTheMoneyArrives()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        HttpClient customer = await CheckedOutAsync(factory, await factory.SeedProductAsync("Classic Roll", 400));
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(o => o.SetProperty(x => x.PaymentStatus, PaymentStatuses.Refunded)));

        foreach (string page in new[] { "/Orders", "/Orders/Confirmation/1" })
        {
            Text(await customer.GetStringAsync(page)).Should().Contain("within 5 to 10 business days").And.NotContain("pickup-details");
        }
    }

    [Test]
    public async Task ARefusedCardOnACustomOrderSaysSoAndShowsWhenToPickUp()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        await SeedQuoteAsync(factory);
        HttpClient guest = factory.CreateBrowser();

        Text(await guest.GetStringAsync("/CustomOrder/quote-token")).Should()
            .Contain("4 to 6 PM").And.Contain("pickup-details").And.NotContain("didn't go through");
        Text(await guest.GetStringAsync("/CustomOrder/quote-token?paid=1")).Should()
            .Contain("Your payment didn't go through").And.Contain("checkout-form");
    }

    [TestCase("friend@example.com", false)]
    [TestCase("Gail@Example.com", true)]
    public async Task AQuoteLinkOnlyJoinsTheAccountItWasSentTo(string signedInAs, bool joins)
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        await SeedQuoteAsync(factory);
        HttpClient visitor = factory.CreateBrowser();
        await visitor.RegisterAsync(signedInAs);

        Text(await visitor.GetStringAsync("/CustomOrder/quote-token")).Should().Contain("checkout-form", "anyone with the link can pay");
        using HttpResponseMessage ask = await visitor.PostEmptyFormAsync("/CustomOrder/quote-token", "/CustomOrder/quote-token?handler=Ask");
        ask.Location().Should().StartWith("/Messages/");

        string userId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == signedInAs).Select(u => u.Id).SingleAsync());
        string? expected = joins ? userId : null;
        (await factory.QueryDbAsync(db => db.Orders.Select(o => o.CustomerId).SingleAsync())).Should().Be(expected ?? "guest:gail@example.com");
        (await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.CustomerId).SingleAsync())).Should().Be(expected);
        (await factory.QueryDbAsync(db => db.Conversations.Select(c => c.CustomerId).SingleAsync())).Should().Be(expected);
    }

    [Test]
    public async Task SwitchingToANextOrderRequestIsRememberedWhenSomethingIsMissing()
    {
        using var factory = new StoreFactory();
        using HttpResponseMessage response = await factory.CreateBrowser().PostFormAsync("/CustomRequest?reason=date", new Dictionary<string, string>
        {
            ["Reason"] = "date", ["Input.RequestType"] = CustomRequestTypes.CatalogRequest,
            ["Input.Name"] = "Gail", ["Input.Email"] = "gail@example.com"
        });

        Text(await response.Content.ReadAsStringAsync()).Should()
            .Contain("Send next order request").And.NotContain("Send date request");
    }

    [Test]
    public async Task AStrangerCannotSeeSomeoneElsesOrder()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        await CheckedOutAsync(factory, await factory.SeedProductAsync("Classic Roll", 400));
        await MarkPaidAsync(factory);
        HttpClient stranger = factory.CreateBrowser();
        await stranger.RegisterAsync("stranger@example.com");

        foreach (string page in new[]
                 {
                     "/Checkout?orderId=1", "/CheckoutResult?orderId=1", "/CheckoutResult?handler=Status&orderId=1",
                     "/Orders/Confirmation/1", "/Orders/Confirmation/1?handler=Calendar"
                 })
        {
            using HttpResponseMessage response = await stranger.GetAsync(page);
            response.StatusCode.Should().NotBe(HttpStatusCode.OK, page);
        }
    }

    [Test]
    public async Task ALinkToAClosedDateSaysItIsClosed()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Classic Roll", 400);

        Text(await factory.CreateBrowser().GetStringAsync("/Catalog?date=2098-12-01")).Should()
            .Contain("December 1, 2098 is closed");
    }

    private static async Task<HttpClient> CheckedOutAsync(StoreFactory factory, int roll)
    {
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("mine@example.com");
        await customer.AddToCartAsync(roll, 2);
        using HttpResponseMessage checkout = await customer.CheckoutAsync();
        checkout.Location().Should().StartWith("/Checkout?orderId=");
        return customer;
    }

    private static Task SeedQuoteAsync(StoreFactory factory) => factory.WithDbAsync(async db =>
    {
        var request = new CustomRequest
        {
            Name = "Gail", Email = "gail@example.com", Description = "Two dozen", RequestType = CustomRequestTypes.CustomDate,
            Status = CustomRequestStatuses.Quoted, QuoteToken = "quote-token", ApprovedPickupWindow = "4 to 6 PM"
        };
        db.CustomRequests.Add(request);
        await db.SaveChangesAsync();
        request.Order = new Order
        {
            CustomerId = "guest:gail@example.com", IsCustomOrder = true, CustomRequestId = request.Id,
            PickupDate = StoreFactory.OpenPickupDate, CreatedAt = DateTimeOffset.UtcNow,
            Items = [new OrderItem { ProductName = "Classic Roll", Quantity = 24, UnitPriceCents = 400 }]
        };
        await db.SaveChangesAsync();
    });

    private static Task MarkPaidAsync(StoreFactory factory) =>
        factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(o => o.SetProperty(x => x.PaymentStatus, PaymentStatuses.Paid)));

    private static Task LimitStockAsync(StoreFactory factory, int rolls) =>
        factory.WithDbAsync(db => db.PickupDayItems.ExecuteUpdateAsync(i => i.SetProperty(x => x.StockLimit, rolls)));

    private static Task AddNextDateAsync(StoreFactory factory, int roll) => factory.WithDbAsync(async db =>
    {
        db.PickupDays.Add(new PickupDay { Date = NextDate, IsPublished = true, Items = [new PickupDayItem { ProductId = roll }] });
        await db.SaveChangesAsync();
    });

    private static Task<HttpResponseMessage> ChangeDateAsync(HttpClient client) =>
        client.PostFormAsync("/Cart", new Dictionary<string, string> { ["pickupDate"] = "2099-01-01", ["newDate"] = "2099-01-08" }, "/Cart?handler=ChangeDate");

    private static string Text(string html) => WebUtility.HtmlDecode(html);
}
