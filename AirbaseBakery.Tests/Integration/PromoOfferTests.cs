using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Promos from the owner's form, through the cart and payment, to the money pages.</summary>
public class PromoOfferTests
{
    private const string Date = "2099-01-01";
    private FakeEmail email = null!;
    private FakeStripe stripe = null!;
    private StoreFactory factory = null!;
    private HttpClient owner = null!;
    private int roll;
    private int orange;

    [SetUp]
    public async Task SetUp()
    {
        email = new FakeEmail();
        stripe = FakeStripe.Accepting();
        factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe, emailDelivery: email);
        roll = await factory.SeedProductAsync("Classic Roll", 500);
        orange = await factory.SeedProductAsync("Orange Roll", 350);
        owner = await factory.CreateOwnerBrowserAsync();
    }

    [TearDown]
    public void TearDown()
    {
        factory.Dispose();
        stripe.Dispose();
    }

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    private async Task CreateAsync(params (string Field, string Value)[] fields)
    {
        HttpResponseMessage answer = await owner.PostFormAsync(
            "/Owner/Promos", fields.ToDictionary(f => $"Input.{f.Field}", f => f.Value), "/Owner/Promos?handler=Create");
        answer.StatusCode.Should().Be(HttpStatusCode.Redirect, await answer.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient client, string? code = null, long? seen = null) =>
        client.PostFormAsync(
            "/Cart",
            new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = code ?? "", ["SeenTotalCents"] = seen?.ToString() ?? "" },
            "/Cart?handler=Checkout");

    private async Task<HttpClient> CustomerAsync(string address = "kim@example.com")
    {
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(address);
        return client;
    }

    private Task<Order> OrderAsync() => factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).OrderByDescending(o => o.Id).FirstAsync());

    [Test]
    public async Task BuyThreeGetTheFourthFreeComesOffByItselfAndIsACostInFinancials()
    {
        await CreateAsync(("DiscountType", "buyget"), ("BuyQuantity", "3"), ("FreeQuantity", "1"), ("IsAutomatic", "true"), ("Title", "Roll Deal"));
        HttpClient kim = await CustomerAsync();
        Text(await kim.GetStringAsync("/Catalog")).Should().Contain("Roll Deal").And.Contain("Buy 3, get 1 free");

        await kim.AddToCartAsync(roll, 3);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Add 1 more and the cheapest one is free.").And.Contain("$15.00");
        await kim.AddToCartAsync(orange, 1);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$3.50").And.Contain("Roll Deal");

        (await CheckoutAsync(kim, seen: 1500)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        Order order = await OrderAsync();
        order.Should().Match<Order>(o => o.SubtotalCents == 1850 && o.DiscountCents == 350 && o.TotalCents == 1500 && o.PromoName == "Roll Deal");
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s
            .SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid).SetProperty(o => o.PaidAt, DateTimeOffset.UtcNow)));

        string money = Text(await owner.GetStringAsync("/Owner/Financials"));
        money.Should().Contain("Promos & gifts").And.Contain("$3.50 off in promos and rewards").And.Contain("Roll Deal");
        Text(await owner.GetStringAsync("/Owner/Promos")).Should().Contain("Cost you $3.50 · brought in $15.00 from 1 order");
    }

    [Test]
    public async Task NobodyPaysMoreThanTheTotalTheySaw()
    {
        await CreateAsync(("DiscountType", "percent"), ("Value", "10"), ("IsAutomatic", "true"));
        HttpClient kim = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        await factory.WithDbAsync(db => db.PromoCodes.ExecuteUpdateAsync(s => s.SetProperty(p => p.IsActive, false)));

        Text(await (await CheckoutAsync(kim, seen: 900)).Content.ReadAsStringAsync()).Should().Contain("Your total changed");
        (await factory.QueryDbAsync(db => db.Orders.AnyAsync())).Should().BeFalse();
        (await CheckoutAsync(kim, seen: 1000)).StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Test]
    public async Task AFreeOrderNeedsNoCardAndGetsItsCodeAndEmail()
    {
        await CreateAsync(("DiscountType", "percent"), ("Value", "100"), ("Code", "ONTHEHOUSE"), ("MaxUses", "1"));
        HttpClient kim = await CustomerAsync();
        await kim.AddToCartAsync(roll, 1);

        HttpResponseMessage placed = await CheckoutAsync(kim, "ONTHEHOUSE");

        placed.Headers.Location!.ToString().Should().Contain("/CheckoutResult");
        Text(await kim.GetStringAsync(placed.Headers.Location)).Should().Contain("Thank you for your order!");
        Order order = await OrderAsync();
        order.Should().Match<Order>(o => o.TotalCents == 0 && o.PaymentStatus == PaymentStatuses.Paid && o.StripePaymentIntentId == null && o.PaidAt != null);
        email.Sent.Should().ContainSingle(m => m.To == "kim@example.com" && m.Subject.Contains("confirmed")).Which.PlainText.Should().Contain("ONTHEHOUSE");
        (await factory.QueryDbAsync(db => db.PromoCodes.SingleAsync())).TimesUsed.Should().Be(1);

        HttpClient second = await CustomerAsync("lee@example.com");
        await second.AddToCartAsync(roll, 1);
        Text(await (await CheckoutAsync(second, "ONTHEHOUSE")).Content.ReadAsStringAsync()).Should().Contain("usage limit");
    }

    [Test]
    public async Task AGuestCantTakeAFreeOrder()
    {
        await CreateAsync(("DiscountType", "percent"), ("Value", "100"), ("Code", "ONTHEHOUSE"));
        HttpClient guest = factory.CreateBrowser();
        await guest.AddToCartAsync(roll, 1);

        HttpResponseMessage answer = await guest.PostFormAsync(
            "/Cart",
            new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = "ONTHEHOUSE", ["GuestName"] = "Gail", ["GuestEmail"] = "gail@example.com" },
            "/Cart?handler=Checkout");

        Text(await answer.Content.ReadAsStringAsync()).Should().Contain("sign in or make an account");
        (await factory.QueryDbAsync(db => db.Orders.AnyAsync())).Should().BeFalse();
    }

    [Test]
    public async Task OncePerCustomerMeansOnce()
    {
        await CreateAsync(("DiscountType", "amount"), ("Value", "2"), ("Code", "HELLO"), ("OncePerCustomer", "true"));
        HttpClient kim = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        (await CheckoutAsync(kim, "HELLO")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid)));

        await kim.AddToCartAsync(roll, 2);
        Text(await (await CheckoutAsync(kim, "HELLO")).Content.ReadAsStringAsync()).Should().Contain("You've already used that offer.");
    }

    [Test]
    public async Task OncePerCustomerCountsAnotherUnpaidCheckoutWithTheSameEmail()
    {
        await CreateAsync(("DiscountType", "amount"), ("Value", "2"), ("Code", "HELLO"), ("OncePerCustomer", "true"));
        async Task<HttpResponseMessage> GuestAsync(string address)
        {
            HttpClient guest = factory.CreateBrowser();
            await guest.AddToCartAsync(roll, 2);
            return await guest.PostFormAsync(
                "/Cart",
                new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = "HELLO", ["GuestName"] = "Kim", ["GuestEmail"] = address },
                "/Cart?handler=Checkout");
        }

        (await GuestAsync("kim@example.com")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        Text(await (await GuestAsync("KIM@example.com")).Content.ReadAsStringAsync()).Should().Contain("another checkout");
        (await GuestAsync("lee@example.com")).StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Test]
    public async Task AGiftOffTheMenuIsOnTheOrderAndItsCostIsCounted()
    {
        await CreateAsync(("DiscountType", "gift"), ("GiftName", "Cocoa mix"), ("GiftCost", "1.25"), ("Minimum", "10"), ("IsAutomatic", "true"));
        HttpClient kim = await CustomerAsync();
        await kim.AddToCartAsync(roll, 1);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Add $5.00 more to get a free Cocoa mix.");
        await kim.AddToCartAsync(roll, 2);
        await CheckoutAsync(kim);
        Order order = await OrderAsync();
        order.Should().Match<Order>(o => o.GiftName == "Cocoa mix" && o.GiftCostCents == 125 && o.TotalCents == o.SubtotalCents);
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s
            .SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid).SetProperty(o => o.PaidAt, DateTimeOffset.UtcNow)));

        Text(await owner.GetStringAsync("/Owner/Orders")).Should().Contain("Pack a free gift: Cocoa mix");
        Text(await owner.GetStringAsync($"/Owner/Labels?date={Date}")).Should().Contain("Cocoa mix");
        Text(await owner.GetStringAsync("/Owner/Financials")).Should().Contain("Promos & gifts");
    }

    [Test]
    public async Task ThePromoWorthMoreWinsAndEditingChangesIt()
    {
        await CreateAsync(("DiscountType", "percent"), ("Value", "5"), ("IsAutomatic", "true"), ("Title", "Small"));
        await CreateAsync(("DiscountType", "percent"), ("Value", "20"), ("IsAutomatic", "true"), ("Title", "Big"));
        await CreateAsync(("DiscountType", "percent"), ("Value", "10"), ("Code", "TEN"));
        HttpClient kim = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$2.00").And.Contain("Big");
        Text(await (await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = "TEN" }, "/Cart?handler=Promo"))
            .Content.ReadAsStringAsync()).Should().Contain("Big already saves you more");

        int big = await factory.QueryDbAsync(db => db.PromoCodes.Where(p => p.Title == "Big").Select(p => p.Id).SingleAsync());
        Text(await owner.GetStringAsync($"/Owner/Promos?edit={big}")).Should().Contain("Change this promo").And.Contain("value=\"20\"");
        await owner.PostFormAsync(
            $"/Owner/Promos?edit={big}",
            new Dictionary<string, string> { ["Input.DiscountType"] = "buyget", ["Input.BuyQuantity"] = "1", ["Input.FreeQuantity"] = "1", ["Input.Title"] = "Two for one" },
            $"/Owner/Promos?edit={big}&handler=Create");
        PromoCode changed = await factory.QueryDbAsync(db => db.PromoCodes.SingleAsync(p => p.Id == big));
        changed.Should().Match<PromoCode>(p => p.IsAutomatic && p.PercentOff == null && p.Kind == PromoKinds.BuyGet);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$5.00").And.Contain("Two for one");
    }

    [TestCase("buyget", "Enter how many they buy.")]
    [TestCase("gift", "Say what the gift is.")]
    [TestCase("percent", "Enter how much to take off.")]
    public async Task AHalfFilledOfferIsNotSaved(string kind, string message)
    {
        HttpResponseMessage answer = await owner.PostFormAsync(
            "/Owner/Promos", new Dictionary<string, string> { ["Input.Code"] = "X", ["Input.DiscountType"] = kind }, "/Owner/Promos?handler=Create");
        Text(await answer.Content.ReadAsStringAsync()).Should().Contain(message);
        (await factory.QueryDbAsync(db => db.PromoCodes.AnyAsync())).Should().BeFalse();
    }
}
