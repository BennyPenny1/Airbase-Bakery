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

    private static Task UseCodeAsync(HttpClient client, string code) =>
        client.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = code }, "/Cart?handler=Promo");

    private async Task<HttpClient> CustomerAsync(string address = "kim@example.com")
    {
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(address);
        return client;
    }

    private Task<Order> OrderAsync() => factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).OrderByDescending(o => o.Id).FirstAsync());

    [Test]
    public async Task BuyThreeGetTheFourthFreeIsACostInFinancials()
    {
        await CreateAsync(("DiscountType", "buyget"), ("BuyQuantity", "3"), ("FreeQuantity", "1"), ("IsAnnounced", "true"), ("Code", "ROLLS"), ("Title", "Roll Deal"));
        HttpClient kim = await CustomerAsync();
        Text(await kim.GetStringAsync("/Catalog")).Should().Contain("Roll Deal").And.Contain("Buy 3, get 1 free").And.Contain("ROLLS</b> in your cart");

        await kim.AddToCartAsync(roll, 3);
        Text(await kim.GetStringAsync("/Cart")).Should().NotContain("Roll Deal", "nothing comes off without its code");
        await UseCodeAsync(kim, "ROLLS");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Add 1 more and the cheapest one is free.").And.Contain("$15.00");
        await kim.AddToCartAsync(orange, 1);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$3.50").And.Contain("Roll Deal");

        (await CheckoutAsync(kim, "ROLLS", 1500)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        Order order = await OrderAsync();
        order.Should().Match<Order>(o => o.SubtotalCents == 1850 && o.DiscountCents == 350 && o.TotalCents == 1500 && o.PromoName == "Roll Deal (ROLLS)");
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s
            .SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid).SetProperty(o => o.PaidAt, DateTimeOffset.UtcNow)));

        string money = Text(await owner.GetStringAsync("/Owner/Financials"));
        money.Should().Contain("Promos & gifts").And.Contain("$3.50 off in promos and rewards").And.Contain("Roll Deal");
        Text(await owner.GetStringAsync("/Owner/Promos")).Should().Contain("Cost you $3.50 · brought in $15.00 from 1 order");
    }

    [Test]
    public async Task NobodyPaysMoreThanTheTotalTheySaw()
    {
        await CreateAsync(("DiscountType", "percent"), ("Value", "10"), ("Code", "TEN"));
        HttpClient kim = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        await UseCodeAsync(kim, "TEN");
        await factory.WithDbAsync(db => db.PromoCodes.ExecuteUpdateAsync(s => s.SetProperty(p => p.PercentOff, 5)));

        Text(await (await CheckoutAsync(kim, "TEN", 900)).Content.ReadAsStringAsync()).Should().Contain("Your total changed");
        (await factory.QueryDbAsync(db => db.Orders.AnyAsync())).Should().BeFalse();
        (await CheckoutAsync(kim, "TEN", 950)).StatusCode.Should().Be(HttpStatusCode.Redirect);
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
    public async Task DollarsOffComesOffOnceTheySpendEnough()
    {
        HttpResponseMessage answer = await owner.PostFormAsync(
            "/Owner/Promos",
            new Dictionary<string, string> { ["Input.Code"] = "X", ["Input.DiscountType"] = "amount", ["Input.Value"] = "5", ["Input.Minimum"] = "5" },
            "/Owner/Promos?handler=Create");
        Text(await answer.Content.ReadAsStringAsync()).Should().Contain("This has to be more than what you take off.");

        HttpClient kim = await CustomerAsync();
        email.Sent.Clear();
        await CreateAsync(
            ("DiscountType", "amount"), ("Value", "3"), ("Minimum", "15"), ("Title", "Stock up"), ("IsAnnounced", "true"), ("Code", "STOCKUP"),
            ("SendEmail", "true"), ("EmailSubject", "{{Discount}}"), ("EmailBody", "Hi"));
        email.Sent.Should().Contain(m => m.To == "kim@example.com" && m.Subject == "$3 off when you spend $15");
        Text(await kim.GetStringAsync("/Catalog")).Should().Contain("$3 off when you spend $15.");
        await kim.AddToCartAsync(roll, 2);
        await UseCodeAsync(kim, "STOCKUP");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Add $5.00 more to get $3 off.").And.NotContain("−$3.00");
        await kim.AddToCartAsync(roll, 1);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$3.00").And.Contain("$12.00");
    }

    [Test]
    public async Task BiggerStepsTakeMoreOffButNeverAddUp()
    {
        HttpClient kim = await CustomerAsync();
        email.Sent.Clear();
        (string, string)[] steps =
        [
            ("Steps.Index", "0"), ("Steps[0].Off", "4"), ("Steps[0].Spend", "20"),
            ("DiscountType", "amount"), ("Value", "2"), ("Minimum", "10"), ("IsAnnounced", "true"), ("Code", "15BACK"),
        ];
        await CreateAsync([.. steps, ("SendEmail", "true"), ("EmailSubject", "{{Discount}}"), ("EmailBody", "Hi")]);
        email.Sent.Should().ContainSingle(m => m.To == "kim@example.com" && m.Subject == "Up to $4 off").Which.PlainText.Should().Contain("Spend $10, get $2 off. Spend $20, get $4 off.");
        Text(await kim.GetStringAsync("/Catalog")).Should().Contain("Get up to $4 off").And.NotContain("Spend $20");
        Text(await owner.GetStringAsync("/Owner/Promos")).Should().Contain("Spend $20, get $4 off.");

        await kim.AddToCartAsync(roll, 1);
        await UseCodeAsync(kim, "15BACK");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Add $5.00 more to get $2 off.").And.NotContain("−$");
        await kim.AddToCartAsync(roll, 1);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$2.00").And.Contain("Add $10.00 more to get $4 off.");
        await kim.AddToCartAsync(roll, 7);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$4.00").And.NotContain("more to get");
        await CheckoutAsync(kim, "15BACK");
        (await OrderAsync()).Should().Match<Order>(o => o.DiscountCents == 400 && o.PromoLabel == "Promo (15BACK)");

        int id = await factory.QueryDbAsync(db => db.PromoCodes.Select(p => p.Id).SingleAsync());
        string edit = $"/Owner/Promos?edit={id}";
        Text(await owner.GetStringAsync(edit)).Should().Contain("name=\"Input.Steps[0].Spend\"").And.Contain("value=\"20\"");
        Dictionary<string, string> changed = steps.ToDictionary(f => $"Input.{f.Item1}", f => f.Item2);
        changed["Input.Steps[0].Off"] = "1";
        Text(await (await owner.PostFormAsync(edit, changed, edit + "&handler=Create")).Content.ReadAsStringAsync()).Should().Contain("Each step has to ask for more");
        changed["Input.Steps[0].Off"] = "";
        Text(await (await owner.PostFormAsync(edit, changed, edit + "&handler=Create")).Content.ReadAsStringAsync()).Should().Contain("Fill in both boxes of each step");
        changed["Input.Steps[0].Spend"] = "";
        await owner.PostFormAsync(edit, changed, edit + "&handler=Create");
        (await factory.QueryDbAsync(db => db.PromoCodes.SingleAsync())).Should().Match<PromoCode>(p => p.MoreSteps.Count == 0 && p.Offer == "$2 off");
    }

    [Test]
    public async Task OncePerCustomerMeansOnce()
    {
        await CreateAsync(("DiscountType", "amount"), ("Value", "2"), ("Minimum", "5"), ("Code", "HELLO"), ("OncePerCustomer", "true"));
        HttpClient kim = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        (await CheckoutAsync(kim, "HELLO")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid)));

        await kim.AddToCartAsync(roll, 2);
        Text(await (await CheckoutAsync(kim, "HELLO")).Content.ReadAsStringAsync()).Should().Contain("You've already used that offer.");
    }

    [Test]
    public async Task ATypedEmailCantBlockSomeoneElsesOffer()
    {
        await CreateAsync(("DiscountType", "amount"), ("Value", "2"), ("Minimum", "5"), ("Title", "Welcome"), ("Code", "HELLO"), ("OncePerCustomer", "true"));
        HttpClient stranger = factory.CreateBrowser();
        await stranger.AddToCartAsync(roll, 2);
        (await stranger.PostFormAsync(
            "/Cart", new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = "HELLO", ["GuestName"] = "X", ["GuestEmail"] = "kim@example.com" }, "/Cart?handler=Checkout"))
            .StatusCode.Should().Be(HttpStatusCode.Redirect);

        HttpClient kim = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        (await CheckoutAsync(kim, "HELLO")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await OrderAsync()).DiscountCents.Should().Be(200);
    }

    [Test]
    public async Task AGiftOffTheMenuIsOnTheOrderAndItsCostIsCounted()
    {
        await CreateAsync(("DiscountType", "gift"), ("GiftName", "Cocoa mix"), ("GiftCost", "1.25"), ("Minimum", "10"), ("Code", "COCOA"));
        HttpClient kim = await CustomerAsync();
        await kim.AddToCartAsync(roll, 1);
        await UseCodeAsync(kim, "COCOA");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Add $5.00 more to get a free Cocoa mix.");
        await kim.AddToCartAsync(roll, 2);
        await CheckoutAsync(kim, "COCOA");
        Order order = await OrderAsync();
        order.Should().Match<Order>(o => o.GiftName == "Cocoa mix" && o.GiftCostCents == 125 && o.TotalCents == o.SubtotalCents);
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s
            .SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid).SetProperty(o => o.PaidAt, DateTimeOffset.UtcNow)));

        Text(await owner.GetStringAsync("/Owner/Orders")).Should().Contain("Pack a free gift: Cocoa mix");
        Text(await owner.GetStringAsync($"/Owner/Labels?date={Date}")).Should().Contain("Cocoa mix");
        Text(await owner.GetStringAsync("/Owner/Financials")).Should().Contain("Promos & gifts");
    }

    [Test]
    public async Task OnePromoIsAnnouncedAtATimeAndACartTakesOneCode()
    {
        await CreateAsync(("DiscountType", "percent"), ("Value", "5"), ("IsAnnounced", "true"), ("Code", "FIVE"));
        Text(await owner.GetStringAsync("/Owner/Promos")).Should().Contain("Only one promo can be announced at a time. Turning this on takes FIVE down.");
        await CreateAsync(("DiscountType", "percent"), ("Value", "20"), ("IsAnnounced", "true"), ("Code", "TWENTY"), ("Title", "Big"));
        HttpClient kim = await CustomerAsync();
        Text(await kim.GetStringAsync("/Catalog")).Should().Contain("TWENTY").And.NotContain("FIVE");
        (await factory.QueryDbAsync(db => db.PromoCodes.CountAsync(p => p.IsAnnounced))).Should().Be(1);

        await kim.AddToCartAsync(roll, 2);
        await UseCodeAsync(kim, "FIVE");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$0.50");
        await UseCodeAsync(kim, "TWENTY");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$2.00").And.NotContain("−$0.50");

        int big = await factory.QueryDbAsync(db => db.PromoCodes.Where(p => p.Title == "Big").Select(p => p.Id).SingleAsync());
        Text(await owner.GetStringAsync($"/Owner/Promos?edit={big}")).Should().Contain("Change this promo").And.Contain("value=\"20\"").And.NotContain("Turning this on");
        await owner.PostFormAsync(
            $"/Owner/Promos?edit={big}",
            new Dictionary<string, string> { ["Input.DiscountType"] = "buyget", ["Input.BuyQuantity"] = "1", ["Input.FreeQuantity"] = "1", ["Input.Title"] = "Two for one" },
            $"/Owner/Promos?edit={big}&handler=Create");
        PromoCode changed = await factory.QueryDbAsync(db => db.PromoCodes.SingleAsync(p => p.Id == big));
        changed.Should().Match<PromoCode>(p => !p.IsAnnounced && p.PercentOff == null && p.Kind == PromoKinds.BuyGet);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$5.00").And.Contain("Two for one");
        Text(await kim.GetStringAsync("/Catalog")).Should().NotContain("Two for one");
    }

    [TestCase("buyget", "Enter how many they buy.")]
    [TestCase("gift", "Say what the gift is.")]
    [TestCase("percent", "Enter how much to take off.")]
    [TestCase("amount", "Enter how much they have to spend.")]
    public async Task AHalfFilledOfferIsNotSaved(string kind, string message)
    {
        HttpResponseMessage answer = await owner.PostFormAsync(
            "/Owner/Promos", new Dictionary<string, string> { ["Input.Code"] = "X", ["Input.DiscountType"] = kind }, "/Owner/Promos?handler=Create");
        Text(await answer.Content.ReadAsStringAsync()).Should().Contain(message);
        (await factory.QueryDbAsync(db => db.PromoCodes.AnyAsync())).Should().BeFalse();
    }
}
