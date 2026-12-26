using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
        await CreateAsync(("DiscountType", "buyget"), ("BuyQuantity", "3"), ("FreeQuantity", "1"), ("IsAnnounced", "true"), ("Code", "ROLLS"));
        HttpClient kim = await CustomerAsync();
        Text(await kim.GetStringAsync("/Catalog")).Should().Contain("Buy 3, get 1 free").And.Contain("ROLLS</b> in your cart");

        await kim.AddToCartAsync(roll, 3);
        Text(await kim.GetStringAsync("/Cart")).Should().NotContain("The cheapest", "nothing comes off without its code");
        await UseCodeAsync(kim, "ROLLS");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Add 1 more and the cheapest one is free.").And.Contain("$15.00");
        await kim.AddToCartAsync(orange, 1);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$3.50").And.Contain("Buy 3, get 1 free (ROLLS)");

        (await CheckoutAsync(kim, "ROLLS", 1500)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        Order order = await OrderAsync();
        order.Should().Match<Order>(o => o.SubtotalCents == 1850 && o.DiscountCents == 350 && o.TotalCents == 1500 && o.PromoName == "Buy 3, get 1 free (ROLLS)");
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s
            .SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid).SetProperty(o => o.PaidAt, DateTimeOffset.UtcNow)));

        string money = Text(await owner.GetStringAsync("/Owner/Financials"));
        money.Should().Contain("Promos & gifts").And.Contain("$3.50 off in promos and rewards").And.Contain("Buy 3, get 1 free (ROLLS)");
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
        await CreateAsync(("DiscountType", "percent"), ("Value", "100"), ("Code", "ONTHEHOUSE"));
        await factory.WithDbAsync(db => db.PromoCodes.ExecuteUpdateAsync(s => s.SetProperty(p => p.MaxUses, 1)));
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
            ("DiscountType", "amount"), ("Value", "3"), ("Minimum", "15"), ("IsAnnounced", "true"), ("Code", "STOCKUP"),
            ("SendEmail", "true"), ("EmailSubject", "{{Discount}}"), ("EmailBody", "Hi"));
        email.Sent.Should().Contain(m => m.To == "kim@example.com" && m.Subject == "$3 off when you spend $15");
        Text(await kim.GetStringAsync("/Catalog")).Should().Contain("Get $3 off when you spend $15");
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
        await CreateAsync(("DiscountType", "amount"), ("Value", "2"), ("Minimum", "5"), ("Code", "HELLO"), ("OncePerCustomer", "true"));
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
    public async Task ThereIsOneMainPromoAtATime()
    {
        await CreateAsync(("DiscountType", "percent"), ("Value", "5"), ("IsAnnounced", "true"), ("Code", "FIVE"));
        async Task<string> TryAsync(params (string Field, string Value)[] more) => Text(await (await owner.PostFormAsync(
            "/Owner/Promos",
            new[] { ("Code", "TWENTY"), ("DiscountType", "percent"), ("Value", "20"), ("IsAnnounced", "true") }.Concat(more).ToDictionary(f => $"Input.{f.Item1}", f => f.Item2),
            "/Owner/Promos?handler=Create")).Content.ReadAsStringAsync());
        (await TryAsync()).Should().Contain("FIVE is already the main promo, with no last day. There can only be one at a time.");
        (await TryAsync(("When", "christmas"))).Should().Contain("FIVE is already the main promo");

        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        await factory.WithDbAsync(db => db.PromoCodes.ExecuteUpdateAsync(s => s.SetProperty(p => p.ExpiresOn, today.AddDays(10))));
        (await TryAsync(("When", "dates"), ("StartsOn", today.AddDays(10).ToString("yyyy-MM-dd")))).Should().Contain("FIVE is already the main promo (until");
        await TryAsync(("When", "dates"), ("StartsOn", today.AddDays(11).ToString("yyyy-MM-dd")));
        (await factory.QueryDbAsync(db => db.PromoCodes.CountAsync(p => p.IsAnnounced))).Should().Be(2, "the next one can wait its turn");
        HttpClient kim = await CustomerAsync();
        Text(await kim.GetStringAsync("/Catalog")).Should().Contain("FIVE").And.NotContain("TWENTY");
        Text(await kim.GetStringAsync("/")).Should().Contain("Get 5% off with code FIVE");

        // Paused, it makes room, and it can't come back while that is taken.
        int five = await factory.QueryDbAsync(db => db.PromoCodes.Where(p => p.Code == "FIVE").Select(p => p.Id).SingleAsync());
        await owner.PostEmptyFormAsync("/Owner/Promos", $"/Owner/Promos?handler=Toggle&id={five}");
        Text(await kim.GetStringAsync("/")).Should().NotContain("with code");
        await CreateAsync(("DiscountType", "percent"), ("Value", "7"), ("IsAnnounced", "true"), ("Code", "SEVEN"), ("When", "dates"), ("ExpiresOn", today.AddDays(5).ToString("yyyy-MM-dd")));
        await owner.PostEmptyFormAsync("/Owner/Promos", $"/Owner/Promos?handler=Toggle&id={five}");
        Text(await owner.GetStringAsync("/Owner/Promos")).Should().Contain("SEVEN is already the main promo");
        (await factory.QueryDbAsync(db => db.PromoCodes.SingleAsync(p => p.Id == five))).IsActive.Should().BeFalse();
    }

    [Test]
    public async Task ACartTakesOneCodeAndEditingChangesIt()
    {
        await CreateAsync(("DiscountType", "percent"), ("Value", "5"), ("Code", "FIVE"));
        await CreateAsync(("DiscountType", "percent"), ("Value", "20"), ("Code", "TWENTY"));
        HttpClient kim = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        await UseCodeAsync(kim, "FIVE");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$0.50");
        await UseCodeAsync(kim, "TWENTY");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$2.00").And.NotContain("−$0.50");

        int big = await factory.QueryDbAsync(db => db.PromoCodes.Where(p => p.Code == "TWENTY").Select(p => p.Id).SingleAsync());
        Text(await owner.GetStringAsync($"/Owner/Promos?edit={big}")).Should().Contain("Change this promo").And.Contain("value=\"20\"");
        await owner.PostFormAsync(
            $"/Owner/Promos?edit={big}",
            new Dictionary<string, string> { ["Input.DiscountType"] = "buyget", ["Input.BuyQuantity"] = "1", ["Input.FreeQuantity"] = "1" },
            $"/Owner/Promos?edit={big}&handler=Create");
        (await factory.QueryDbAsync(db => db.PromoCodes.SingleAsync(p => p.Id == big))).Should().Match<PromoCode>(p => p.PercentOff == null && p.Kind == PromoKinds.BuyGet);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$5.00").And.Contain("Buy 1, get 1 free (TWENTY)");
    }

    [Test]
    public async Task CustomersAreToldWhichBakesACodeIsFor()
    {
        HttpClient kim = await CustomerAsync();
        email.Sent.Clear();
        await CreateAsync(("DiscountType", "percent"), ("Value", "10"), ("Code", "ORANGE"), ("IsAnnounced", "true"), ("BakeIds", orange.ToString()), ("SendEmail", "true"));
        email.Sent.Should().ContainSingle(m => m.To == "kim@example.com" && m.Subject.Contains("10% off Orange Roll"));
        Text(await kim.GetStringAsync("/")).Should().Contain("Get 10% off Orange Roll with code ORANGE");
        Text(await kim.GetStringAsync("/Catalog")).Should().Contain("Get 10% off Orange Roll</strong>");
        await kim.AddToCartAsync(roll, 1);
        await UseCodeAsync(kim, "ORANGE");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("10% off isn't for the bakes in your cart.").And.Contain("This code is only for Orange Roll.");
    }

    [Test]
    public async Task ASeasonsPromoIsTheMainOneAndEmailsEveryoneOnItsFirstMorning()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 11, 20, 18, 0, 0, TimeSpan.Zero));
        Dictionary<string, string?> settings = FakeStripe.Settings();
        settings["Stripe:PublicOrigin"] = "https://shop.example";
        using var shop = new StoreFactory(settings, emailDelivery: email, clock: clock);
        await shop.SeedProductAsync("Classic Roll", 500);
        await shop.CreateBrowser().RegisterAsync("kim@example.com");
        HttpClient boss = await shop.CreateOwnerBrowserAsync();
        email.Sent.Clear();
        Text(await boss.GetStringAsync("/Owner/Theme")).Should().Contain("forSeason=christmas");
        Text(await boss.GetStringAsync("/Owner/Promos?forSeason=christmas")).Should().MatchRegex("<option[^>]*(selected[^>]*value=\"christmas\"|value=\"christmas\"[^>]*selected)");
        (await boss.PostFormAsync(
            "/Owner/Promos",
            new Dictionary<string, string> { ["Input.Code"] = "CHRISTMAS15", ["Input.DiscountType"] = "percent", ["Input.Value"] = "15", ["Input.When"] = "christmas", ["Input.SendEmail"] = "true" },
            "/Owner/Promos?handler=Create")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        PromoCode promo = await shop.QueryDbAsync(db => db.PromoCodes.SingleAsync());
        promo.Should().Match<PromoCode>(p => p.IsAnnounced && p.StartsOn == new DateOnly(2026, 11, 27) && p.ExpiresOn == new DateOnly(2026, 12, 26) && p.EmailOn == p.StartsOn);
        Text(await boss.GetStringAsync("/Owner/Theme")).Should().Contain(">CHRISTMAS15</a>").And.NotContain("forSeason=christmas");
        Text(await boss.GetStringAsync("/?season=christmas")).Should().Contain("Get 15% off with code CHRISTMAS15", "the preview shows what is coming");

        async Task TimerAsync()
        {
            using IServiceScope scope = shop.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<PromoMailing>().SendDueAsync("https://shop.example");
        }

        async Task PauseAsync(bool isPaused)
        {
            using IServiceScope scope = shop.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<StoreCalendar>().SetOrderPauseAsync(isPaused, null);
        }

        HttpClient guest = shop.CreateBrowser();
        await TimerAsync();
        Text(await guest.GetStringAsync("/")).Should().NotContain("CHRISTMAS15");
        clock.Now = new DateTimeOffset(2026, 11, 27, 6, 0, 0, TimeSpan.Zero);
        await TimerAsync();
        email.Sent.Should().BeEmpty("it isn't morning yet");

        clock.Now = new DateTimeOffset(2026, 11, 27, 18, 0, 0, TimeSpan.Zero);
        await PauseAsync(true);
        await TimerAsync();
        email.Sent.Should().BeEmpty("nobody can order while the shop is paused");
        await PauseAsync(false);
        await TimerAsync();
        await TimerAsync();
        email.Sent.Should().ContainSingle(m => m.To == "kim@example.com" && m.Subject == "Christmas at Airbase Bakery: 15% off with code CHRISTMAS15");
        Text(await guest.GetStringAsync("/")).Should().Contain("Merry Christmas").And.Contain("Get 15% off with code CHRISTMAS15");
        Text(await guest.GetStringAsync("/Catalog")).Should().Contain("Get 15% off for Christmas");

        // It ends with the season, and saving it again sets it up for the next one.
        clock.Now = new DateTimeOffset(2026, 12, 28, 18, 0, 0, TimeSpan.Zero);
        Text(await guest.GetStringAsync("/")).Should().NotContain("CHRISTMAS15");
        boss = await shop.CreateOwnerBrowserAsync(); // signed out by now
        string edit = $"/Owner/Promos?edit={promo.Id}";
        await boss.PostFormAsync(
            edit,
            new Dictionary<string, string> { ["Input.DiscountType"] = "percent", ["Input.Value"] = "15", ["Input.When"] = "christmas", ["Input.SendEmail"] = "true" },
            edit + "&handler=Create");
        (await shop.QueryDbAsync(db => db.PromoCodes.Include(p => p.EmailDeliveries).SingleAsync())).Should()
            .Match<PromoCode>(p => p.StartsOn == new DateOnly(2027, 11, 26) && p.EmailOn == p.StartsOn && p.EmailDeliveries.Count == 0);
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
