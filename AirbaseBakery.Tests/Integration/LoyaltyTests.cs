using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Earning points, trading them for rewards, using those once, and what the owner sees of it.</summary>
public class LoyaltyTests
{
    private const string Date = "2099-01-01";
    private const string Page = "/Owner/Loyalty";
    private FakeEmail email = null!;
    private FakeStripe stripe = null!;
    private StoreFactory factory = null!;
    private HttpClient owner = null!;
    private int roll;

    [SetUp]
    public async Task SetUp()
    {
        email = new FakeEmail();
        stripe = FakeStripe.Accepting();
        factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe, emailDelivery: email);
        roll = await factory.SeedProductAsync("Classic Roll", 500);
        owner = await factory.CreateOwnerBrowserAsync();
    }

    [TearDown]
    public void TearDown()
    {
        factory.Dispose();
        stripe.Dispose();
    }

    private static string Text(string html) => WebUtility.HtmlDecode(html);

    private async Task<string> PostAsync(string handler, string prefix, params (string Field, string Value)[] fields)
    {
        HttpResponseMessage answer = await owner.PostFormAsync(
            $"{Page}?tab=setup", fields.ToDictionary(f => $"{prefix}.{f.Field}", f => f.Value), $"{Page}?handler={handler}");
        return answer.StatusCode == HttpStatusCode.Redirect ? string.Empty : Text(await answer.Content.ReadAsStringAsync());
    }

    private Task<string> SetUpProgramAsync(params (string Field, string Value)[] more) =>
        PostAsync("Setup", "Setup",
        [
            ("IsOn", "true"), ("Name", "Crumb Club"), ("PointName", "crumb"), ("PointsName", "crumbs"), ("PointsPerDollar", "10"),
            ("RewardPoints", "60"), ("CountCustomOrders", "true"), .. more
        ]);

    /// <summary>Swaps the free bake for one with other points or rules.</summary>
    private Task UseRewardAsync(LoyaltyReward reward) => factory.WithDbAsync(async db =>
    {
        await db.LoyaltyRewards.ExecuteDeleteAsync();
        db.LoyaltyRewards.Add(reward);
        await db.SaveChangesAsync();
    });

    private async Task<(HttpClient Client, string Id)> CustomerAsync(string address = "kim@example.com")
    {
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync(address);
        return (client, await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == address).Select(u => u.Id).SingleAsync()));
    }

    private Task GiveAsync(string userId, int points) =>
        factory.WithDbAsync(async db =>
        {
            db.LoyaltyEntries.Add(new LoyaltyEntry { UserId = userId, Points = points, Note = "Test", At = DateTimeOffset.UtcNow, SpendableOn = new DateOnly(2020, 1, 1) });
            await db.SaveChangesAsync();
        });

    private async Task<LoyaltyBalance> BalanceAsync(string userId)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<Loyalty>().BalanceAsync(userId);
    }

    private static Task<HttpResponseMessage> CheckoutAsync(HttpClient client, string? code = null) =>
        client.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = code ?? "" }, "/Cart?handler=Checkout");

    private async Task PayAsync(int orderId, int cents)
    {
        stripe.Intents.Values.Last().Status = "succeeded";
        string payload = StripePayloads.PaymentIntentEvent($"evt_{orderId}", "payment_intent.succeeded", $"pi_fake_{orderId}", cents);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/stripe/webhook") { Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", FakeStripe.Sign(payload));
        (await factory.CreateBrowser().SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private Task<PromoCode> MineAsync() => factory.QueryDbAsync(db => db.PromoCodes.SingleAsync(p => p.RewardId != null));

    [Test]
    public async Task NothingShowsUntilTheOwnerTurnsItOn()
    {
        (HttpClient kim, _) = await CustomerAsync();
        (await kim.GetAsync("/Rewards")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await kim.GetStringAsync("/")).Should().NotContain("/Rewards");

        await SetUpProgramAsync();

        (await kim.GetStringAsync("/")).Should().Contain("/Rewards").And.NotContain("Crumb Club", "the menu has room for one word");
        const string menuLink = "m-text-4\" href=\"/Rewards\"";
        (await kim.GetStringAsync("/Orders")).Should().MatchRegex("seg-btn[^>]*href=\"/Rewards\"", "a customer has it under Account").And.NotContain(menuLink);
        (await kim.GetStringAsync("/Rewards")).Should().MatchRegex("seg-btn active[^>]*href=\"/Rewards\"");
        (await factory.CreateBrowser().GetStringAsync("/")).Should().Contain(menuLink, "a visitor has no account to find it in");
        Text(await factory.CreateBrowser().GetStringAsync("/Rewards")).Should().Contain("Every $1 you spend earns 10 crumbs").And.Contain("Join for free");
    }

    [Test]
    public async Task APaidOrderEarnsAndARefundTakesItBack()
    {
        await SetUpProgramAsync(("FirstOrderPoints", "50"));
        (HttpClient kim, string id) = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("This order earns you").And.Contain("100 crumbs");
        await CheckoutAsync(kim);
        (await BalanceAsync(id)).Coming.Should().Be(0, "nothing is paid yet");

        await PayAsync(1, 1000);
        await PayAsync(1, 1000); // Stripe may send it twice

        (await BalanceAsync(id)).Should().Be(new LoyaltyBalance(0, 150, null));
        email.Sent.Single(m => m.To == "kim@example.com" && m.Subject.Contains("confirmed")).PlainText.Should().Contain("You earned 150 crumbs");
        Text(await kim.GetStringAsync("/CheckoutResult?orderId=1")).Should().Contain("150 crumbs");

        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Refund&id=1");
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync())).PaymentStatus.Should().Be(PaymentStatuses.Refunded);
        (await BalanceAsync(id)).Should().Be(LoyaltyBalance.None);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task TheExtraIsOnlyForSomeonesFirstOrderEver(bool asGuest)
    {
        (HttpClient kim, string id) = await CustomerAsync();
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(new Order
            {
                CustomerId = asGuest ? "guest-1" : id, GuestEmail = asGuest ? "Kim@example.com" : null, PickupDate = new DateOnly(2020, 1, 4),
                CreatedAt = DateTimeOffset.UtcNow.AddYears(-1), PaymentStatus = PaymentStatuses.Paid, FulfillmentStatus = FulfillmentStatuses.Collected,
                Items = [new OrderItem { ProductId = roll, ProductName = "Classic Roll", Quantity = 1, UnitPriceCents = 500 }]
            });
            await db.SaveChangesAsync();
        });
        await SetUpProgramAsync(("FirstOrderPoints", "50"));
        Text(await kim.GetStringAsync("/Rewards")).Should().NotContain("first order");

        await kim.AddToCartAsync(roll, 2);
        await CheckoutAsync(kim);
        await PayAsync(2, 1000);

        (await BalanceAsync(id)).Coming.Should().Be(100);
    }

    [Test]
    public async Task ARewardIsUsedOnceByItsOwnerAndShowsAsItsOwnCost()
    {
        await SetUpProgramAsync();
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 100);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());

        await kim.PostEmptyFormAsync("/Rewards", $"/Rewards?handler=Claim&id={reward}");
        Text(await kim.GetStringAsync("/Rewards")).Should().Contain("Ready to use").And.Contain("A free bake").And.Contain("20 to go");
        PromoCode mine = await MineAsync();
        (await BalanceAsync(id)).Ready.Should().Be(40);

        // Someone else who has the code can't use it.
        (HttpClient lee, _) = await CustomerAsync("lee@example.com");
        await lee.AddToCartAsync(roll, 2);
        Text(await (await CheckoutAsync(lee, mine.Code)).Content.ReadAsStringAsync()).Should().Contain("reserved for specific customers");

        await kim.AddToCartAsync(roll, 3);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Promos & rewards").And.Contain("1 saved");
        (await CheckoutAsync(kim, mine.Code)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        Order order = await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync());
        order.Should().Match<Order>(o => o.IsReward && o.DiscountCents == 500 && o.TotalCents == 1000 && o.PromoName == "A free bake");
        await PayAsync(order.Id, 1000);

        (await MineAsync()).TimesUsed.Should().Be(1);
        await kim.AddToCartAsync(roll, 3);
        Text(await kim.GetStringAsync("/Cart")).Should().NotContain("1 saved").And.Contain("One offer per pickup date");
        Text(await (await CheckoutAsync(kim, mine.Code)).Content.ReadAsStringAsync()).Should().Contain("usage limit");

        string money = Text(await owner.GetStringAsync("/Owner/Financials"));
        money.Should().Contain("Loyalty rewards").And.Contain("\"label\":\"Loyalty rewards\",\"cents\":500");
        money.Should().NotContain("\"name\":\"Promos & gifts\"");
        Text(await owner.GetStringAsync($"{Page}?tab=customers")).Should().Contain("took off $5.00");
        Text(await owner.GetStringAsync("/Owner/Promos")).Should().NotContain(mine.Code);
    }

    [Test]
    public async Task TwoCheckoutsAtOnceCantShareAReward()
    {
        await SetUpProgramAsync();
        await UseRewardAsync(new LoyaltyReward { FreeQuantity = 1, Points = 50 });
        (_, string id) = await CustomerAsync();
        await GiveAsync(id, 50);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());
        using IServiceScope scope = factory.Services.CreateScope();
        string code = (await scope.ServiceProvider.GetRequiredService<Loyalty>().ClaimAsync(id, reward)).Code;

        // Straight to the order, as when both requests looked for an unfinished checkout before either had one.
        Task<Order> OrderAsync() => scope.ServiceProvider.GetRequiredService<PickupOrders>()
            .CreateAsync(id, DateOnly.Parse(Date), new Dictionary<int, int> { [roll] = 2 }, null, code);
        await OrderAsync();

        await FluentActions.Awaiting(OrderAsync).Should().ThrowAsync<ArgumentException>().WithMessage("*another checkout*");
    }

    [Test]
    public async Task ARewardCantGoIntoAnOrderAndBackIntoPointsAtOnce()
    {
        await SetUpProgramAsync();
        await UseRewardAsync(new LoyaltyReward { FreeQuantity = 1, Points = 50 });
        (_, string id) = await CustomerAsync();
        await GiveAsync(id, 50);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());
        for (int round = 0; round < 10; round++)
        {
            using IServiceScope a = factory.Services.CreateScope(), b = factory.Services.CreateScope();
            PromoCode mine = await a.ServiceProvider.GetRequiredService<Loyalty>().ClaimAsync(id, reward);
            async Task<bool> WorksAsync(Func<Task> action)
            {
                try
                {
                    await action();
                    return true;
                }
                catch (ArgumentException)
                {
                    return false;
                }
            }

            bool[] worked = await Task.WhenAll(
                Task.Run(() => WorksAsync(() => a.ServiceProvider.GetRequiredService<Loyalty>().ReturnAsync(id, mine.Id))),
                Task.Run(() => WorksAsync(() => b.ServiceProvider.GetRequiredService<PickupOrders>()
                    .CreateAsync(id, DateOnly.Parse(Date), new Dictionary<int, int> { [roll] = 1 }, null, mine.Code))));
            worked.Count(w => w).Should().Be(1);
            await factory.WithDbAsync(async db =>
            {
                await db.Orders.ExecuteDeleteAsync();
                await db.PromoCodes.ExecuteDeleteAsync();
                await db.LoyaltyEntries.ExecuteDeleteAsync();
            });
            await GiveAsync(id, 50);
        }
    }

    [Test]
    public async Task AFreeOrderIsNoFirstOrderAndCancellingItTalksAboutTheReward()
    {
        await SetUpProgramAsync(("FirstOrderPoints", "100"));
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 60);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());
        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.FreeRefundDeadlineDate, new DateOnly(2098, 12, 30))));
        await kim.AddToCartAsync(roll, 1);
        await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date }, $"/Cart?handler=Reward&rewardId={reward}");
        await CheckoutAsync(kim, (await MineAsync()).Code);

        (await BalanceAsync(id)).Should().Be(LoyaltyBalance.None, "nothing was paid");
        Text(await kim.GetStringAsync("/Orders")).Should().Contain("You'll get your reward back too.").And.NotContain("$0.00 back");
        await kim.PostEmptyFormAsync("/Orders", "/Orders?handler=SelfRefund&id=1");
        Text(await kim.GetStringAsync("/Orders")).Should().Contain("Your reward is ready to use again.").And.NotContain("goes back to");

        // A cancelled order doesn't stop them from changing it back.
        await kim.PostEmptyFormAsync("/Rewards", $"/Rewards?handler=Return&id={(await MineAsync()).Id}");
        (await BalanceAsync(id)).Ready.Should().Be(60);
    }

    [Test]
    public async Task TheOwnerCantTakeMorePointsThanThereAre()
    {
        await SetUpProgramAsync();
        (_, string id) = await CustomerAsync();
        await GiveAsync(id, 60);

        HttpResponseMessage answer = await owner.PostFormAsync(
            $"{Page}?tab=customers&who={id}", new Dictionary<string, string> { ["Give.Points"] = "-100", ["Give.Note"] = "Oops" }, $"{Page}?tab=customers&who={id}&handler=Give");

        Text(await answer.Content.ReadAsStringAsync()).Should().Contain("You can't take more than that");
        (await BalanceAsync(id)).Ready.Should().Be(60);
    }

    [Test]
    public async Task PointsWaitUntilTheOrderCantBeCancelledAnyMore()
    {
        await SetUpProgramAsync();
        (HttpClient kim, _) = await CustomerAsync();
        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.FreeRefundDeadlineDate, d => d.Date)));
        await kim.AddToCartAsync(roll, 2);
        await CheckoutAsync(kim);
        await PayAsync(1, 1000);

        (await factory.QueryDbAsync(db => db.LoyaltyEntries.SingleAsync())).SpendableOn.Should().Be(new DateOnly(2099, 1, 2));
    }

    [Test]
    public async Task ARefundedOrderGivesTheRewardBackOnce()
    {
        await SetUpProgramAsync();
        await UseRewardAsync(new LoyaltyReward { FreeQuantity = 1, Points = 50 });
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 50);
        await kim.AddToCartAsync(roll, 2);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());

        // In one press from the cart.
        await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date }, $"/Cart?handler=Reward&rewardId={reward}");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$5.00").And.Contain("name=\"count\" value=\"1\"");
        PromoCode mine = await MineAsync();
        await CheckoutAsync(kim, mine.Code);
        await PayAsync(1, 500);
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Refund&id=1");
        (await MineAsync()).TimesUsed.Should().Be(0);

        // Used again: looking at the first order once more must not free it a second time.
        await kim.AddToCartAsync(roll, 2);
        await CheckoutAsync(kim, mine.Code);
        await PayAsync(2, 500);
        await factory.WithDbAsync(db => Loyalty.SyncOrderAsync(db, 1, DateTimeOffset.UtcNow));
        (await MineAsync()).TimesUsed.Should().Be(1);
    }

    [Test]
    public async Task PointsAreNotSpentOnARewardThatDoesNothingForTheCart()
    {
        await SetUpProgramAsync();
        await UseRewardAsync(new LoyaltyReward { FreeQuantity = 1, MinimumCents = 3000, Points = 50 });
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 50);
        await kim.AddToCartAsync(roll, 2);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());

        await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date }, $"/Cart?handler=Reward&rewardId={reward}");

        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Add $20.00 more");
        (await BalanceAsync(id)).Ready.Should().Be(50);
    }

    [Test]
    public async Task PointsCantBeSpentTwiceAndUnusedRewardsTurnBackIntoPoints()
    {
        await SetUpProgramAsync();
        await UseRewardAsync(new LoyaltyReward { FreeQuantity = 1, Points = 50 });
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 60);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());

        for (int i = 0; i < 2; i++)
        {
            await kim.PostEmptyFormAsync("/Rewards", $"/Rewards?handler=Claim&id={reward}");
        }

        PromoCode mine = await MineAsync(); // only one
        (await BalanceAsync(id)).Ready.Should().Be(10);

        (HttpClient lee, _) = await CustomerAsync("lee@example.com");
        await lee.PostEmptyFormAsync("/Rewards", $"/Rewards?handler=Return&id={mine.Id}");
        (await BalanceAsync(id)).Ready.Should().Be(10, "nobody else can give it back");

        await kim.PostEmptyFormAsync("/Rewards", $"/Rewards?handler=Return&id={mine.Id}");
        (await BalanceAsync(id)).Ready.Should().Be(60);
        (await factory.QueryDbAsync(db => db.PromoCodes.AnyAsync())).Should().BeFalse();
    }

    [Test]
    public async Task TheOwnerGivesPointsAndEarlierOrdersNeverEarn()
    {
        (HttpClient kim, string id) = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        await CheckoutAsync(kim);
        await PayAsync(1, 1000);
        await SetUpProgramAsync();
        (await BalanceAsync(id)).Coming.Should().Be(0);

        await owner.PostFormAsync(
            $"{Page}?tab=customers&who={id}", new Dictionary<string, string> { ["Give.Points"] = "25", ["Give.Note"] = "Cash at the gate" }, $"{Page}?handler=Give&who={id}");
        (await BalanceAsync(id)).Ready.Should().Be(25);
        Text(await kim.GetStringAsync("/Rewards")).Should().Contain("Cash at the gate");
        Text(await owner.GetStringAsync($"{Page}?tab=customers&search=kim&who={id}")).Should().Contain("Cash at the gate").And.Contain("kim@example.com");
    }

    /// <summary>Someone with points for three free bakes who already used one on Cookies ($8).</summary>
    private async Task<(HttpClient Client, int Mini)> WithAFreeCookiesRollAsync()
    {
        await SetUpProgramAsync();
        int cookies = await factory.SeedProductAsync("Cookies", 800);
        int mini = await factory.SeedProductAsync("Mini Roll", 300);
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 180);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());
        await kim.AddToCartAsync(cookies, 2);
        await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date }, $"/Cart?handler=Reward&rewardId={reward}");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Your cheapest bake is the free one: Cookies, $8.00");
        (await CheckoutAsync(kim, (await MineAsync()).Code)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        await PayAsync(1, 800);
        return (kim, mini);
    }

    private Task<Order> LastOrderAsync() => factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).OrderByDescending(o => o.Id).FirstAsync());

    private Task<HttpResponseMessage> UseAsync(HttpClient client, int count, string date = Date, bool switchOffer = false) =>
        client.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = date, ["SwitchOffer"] = switchOffer ? "true" : "false" }, $"/Cart?handler=Reward&rewardId=1&count={count}");

    private Task<List<PromoCode>> AllMineAsync() => factory.QueryDbAsync(db => db.PromoCodes.Where(p => p.RewardId != null).OrderBy(p => p.Id).ToListAsync());

    [Test]
    public async Task FreeRollsAreSavedUpAndUsedTogetherOnOneOrder()
    {
        await SetUpProgramAsync();
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 190);
        await kim.PostEmptyFormAsync("/Rewards", "/Rewards?handler=Claim&id=1");
        await kim.PostEmptyFormAsync("/Rewards", "/Rewards?handler=Claim&id=1");
        Text(await kim.GetStringAsync("/Rewards")).Should().Contain("2 free bakes");
        await kim.AddToCartAsync(roll, 4);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("2 saved, then 60 crumbs each");

        // Two saved ones and one more for points, all on one code.
        await UseAsync(kim, 3);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("3 free bakes").And.Contain("−$15.00");
        (await BalanceAsync(id)).Ready.Should().Be(10);
        PromoCode three = (await AllMineAsync()).Single();
        three.Should().Match<PromoCode>(p => p.FreeQuantity == 3 && p.RewardPoints == 180);
        await CheckoutAsync(kim, three.Code);
        (await LastOrderAsync()).Should().Match<Order>(o => o.IsReward && o.DiscountCents == 1500 && o.TotalCents == 500 && o.PromoName == "3 free bakes");
        await PayAsync(1, 500);
        Text(await owner.GetStringAsync($"{Page}?tab=customers")).Should().MatchRegex(@"Rewards used</dt><dd[^>]*>3 <small[^>]*>took off \$15\.00");

        // Cancelled, all three come back, and they can be used apart. No points are lost on the way.
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Refund&id=1");
        await kim.AddToCartAsync(roll, 4);
        await UseAsync(kim, 1);
        (await AllMineAsync()).Select(p => (p.FreeQuantity, p.RewardPoints)).Should().Equal((1, 60), (2, 120));
        foreach (PromoCode mine in await AllMineAsync())
        {
            await kim.PostEmptyFormAsync("/Rewards", $"/Rewards?handler=Return&id={mine.Id}");
        }

        (await BalanceAsync(id)).Ready.Should().Be(190);
    }

    [Test]
    public async Task FreeRollsAreNeverWastedOrPaidForTwice()
    {
        await SetUpProgramAsync();
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 200);
        await kim.AddToCartAsync(roll, 2);
        await UseAsync(kim, 3);
        (await BalanceAsync(id)).Ready.Should().Be(80, "two bakes can only use two");

        // One bake less: one goes back to being saved.
        await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["pickupDate"] = Date, ["productId"] = $"{roll}", ["quantity"] = "1" }, "/Cart?handler=Update");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("2 saved").And.Contain("name=\"count\" value=\"1\"");
        (await AllMineAsync()).Select(p => p.FreeQuantity).Should().Equal(1, 1);

        // In a checkout they left, then changed their mind in the cart.
        await kim.AddToCartAsync(roll, 3);
        await CheckoutAsync(kim, (await AllMineAsync())[0].Code);
        await UseAsync(kim, 2);
        (await BalanceAsync(id)).Ready.Should().Be(80);
        (await AllMineAsync()).Select(p => p.FreeQuantity).Should().Equal(2);
        (await LastOrderAsync()).PaymentStatus.Should().Be(PaymentStatuses.Expired);

        // None takes them off, and they stay theirs.
        await UseAsync(kim, 0);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("name=\"count\" value=\"0\"").And.Contain("2 saved");
    }

    [Test]
    public async Task TwoPressesAtOnceCantUseAFreeRollTwice()
    {
        await SetUpProgramAsync();
        (_, string id) = await CustomerAsync();
        await GiveAsync(id, 120);
        using IServiceScope a = factory.Services.CreateScope(), b = factory.Services.CreateScope();
        await Task.WhenAll(
            Task.Run(() => a.ServiceProvider.GetRequiredService<Loyalty>().TakeAsync(id, 1, 2)),
            Task.Run(() => b.ServiceProvider.GetRequiredService<Loyalty>().TakeAsync(id, 1, 2)));

        (await AllMineAsync()).Sum(p => p.FreeQuantity).Should().Be(2);
        (await BalanceAsync(id)).Ready.Should().Be(0);
        await FluentActions.Awaiting(() => a.ServiceProvider.GetRequiredService<Loyalty>().TakeAsync(id, 1, 3)).Should().ThrowAsync<ArgumentException>().WithMessage("You need 60 crumbs more*");
    }

    [Test]
    public async Task AFreeRollCanBecomeTwoWhenAddingToAnOrder()
    {
        await SetUpProgramAsync();
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 180);
        await kim.AddToCartAsync(roll, 2);
        await UseAsync(kim, 1);
        await CheckoutAsync(kim, (await AllMineAsync())[0].Code);
        await PayAsync(1, 500);

        await kim.AddToCartAsync(roll, 2);
        await UseAsync(kim, 2, switchOffer: true);
        await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = (await AllMineAsync())[1].Code, ["SwitchOffer"] = "true" }, "/Cart?handler=Checkout");
        (await LastOrderAsync()).Should().Match<Order>(o => o.Id == 2 && o.DiscountCents == 1000 && o.TotalCents == 500);
    }

    [Test]
    public async Task ARefundMakesRoomOnALimitedCode()
    {
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode { Code = "FIRST1", PercentOff = 10, MaxUses = 1, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        (HttpClient kim, _) = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        await CheckoutAsync(kim, "FIRST1");
        await PayAsync(1, 900);
        (await factory.QueryDbAsync(db => db.PromoCodes.SingleAsync())).TimesUsed.Should().Be(1);

        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Refund&id=1");
        (await factory.QueryDbAsync(db => db.PromoCodes.SingleAsync())).TimesUsed.Should().Be(0);
    }

    [Test]
    public async Task AFreeRollMovesToACheaperBakeAddedLater()
    {
        (HttpClient kim, int mini) = await WithAFreeCookiesRollAsync();

        await kim.AddToCartAsync(roll, 2);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("That was Cookies at $8.00. You're adding Classic Roll at $5.00, so that one is free now and you pay the $3.00 difference.").And.Contain("$13.00");
        await CheckoutAsync(kim);
        Order second = await LastOrderAsync();
        second.Should().Match<Order>(o => o.Id == 2 && o.TotalCents == 1300 && o.RewardChangeCents == 300 && !o.IsReward);
        second.Bakes.Sum(i => i.Quantity).Should().Be(2, "the difference isn't something to bake");
        await PayAsync(2, 1300);

        // Only the rest of the way down the next time, and nothing for a bake that isn't cheaper.
        await kim.AddToCartAsync(mini, 1);
        await CheckoutAsync(kim);
        (await LastOrderAsync()).Should().Match<Order>(o => o.Id == 3 && o.TotalCents == 500 && o.RewardChangeCents == 200);
        await PayAsync(3, 500);
        await kim.AddToCartAsync(roll, 1);
        await CheckoutAsync(kim);
        (await LastOrderAsync()).Should().Match<Order>(o => o.Id == 4 && o.TotalCents == 500 && o.RewardChangeCents == 0);

        // Cancelling the cheap one gives its difference back, and adding it again charges the same again.
        await PayAsync(4, 500);
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Refund&id=3");
        await kim.AddToCartAsync(mini, 1);
        await CheckoutAsync(kim);
        (await LastOrderAsync()).Should().Match<Order>(o => o.TotalCents == 500 && o.RewardChangeCents == 200);
    }

    [Test]
    public async Task APickupDateGetsOneOffer()
    {
        (HttpClient kim, _) = await WithAFreeCookiesRollAsync();
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode { Code = "SAVE15", PercentOff = 15, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());
        await kim.AddToCartAsync(roll, 2);
        string cart = Text(await kim.GetStringAsync("/Cart"));
        cart.Should().Contain("One offer per pickup date").And.Contain("You already used A free bake for").And.Contain("Switch to another offer");

        // Nor by sending the form anyway, and no points are spent on it.
        await CheckoutAsync(kim, "SAVE15");
        await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date }, $"/Cart?handler=Reward&rewardId={reward}");
        (await LastOrderAsync()).Id.Should().Be(1);
        (await factory.QueryDbAsync(db => db.PromoCodes.CountAsync(p => p.RewardId != null))).Should().Be(1);

        // A cancelled order gives the offer back.
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Refund&id=1");
        await CheckoutAsync(kim, "SAVE15");
        (await LastOrderAsync()).Should().Match<Order>(o => o.Id == 2 && o.DiscountCents == 150 && o.RewardChangeCents == 0);
    }

    [Test]
    public async Task AnOfferCanBeSwitchedAndThePointsComeBackAfterPickup()
    {
        (HttpClient kim, _) = await WithAFreeCookiesRollAsync();
        string id = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "kim@example.com").Select(u => u.Id).SingleAsync());
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode { Code = "SAVE25", PercentOff = 25, CreatedAt = DateTimeOffset.UtcNow });
            db.PromoCodes.Add(new PromoCode { Code = "HUGE", PercentOff = 90, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        LoyaltyBalance before = await BalanceAsync(id);
        Task<HttpResponseMessage> SwitchAsync(string handler, string code) => kim.PostFormAsync(
            "/Cart", new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = code, ["SwitchOffer"] = "true" }, $"/Cart?handler={handler}");

        // 25% of all $26, and the free $8 roll is paid back: 10 + 8 - 6.50.
        await kim.AddToCartAsync(roll, 2);
        await SwitchAsync("Promo", "HUGE");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("more than you're adding now");
        await SwitchAsync("Promo", "SAVE25");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Reward taken off: A free bake").And.Contain("Your 60 crumbs come back after your pickup").And.Contain("$11.50");
        // Going straight to checkout with a new code says to press Switch.
        string missed = Text(await (await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = "SAVE25" }, "/Cart?handler=Checkout")).Content.ReadAsStringAsync());
        missed.Should().Contain("Press Switch to use this code");
        (await LastOrderAsync()).Id.Should().Be(1);

        await SwitchAsync("Checkout", "SAVE25");
        (await LastOrderAsync()).Should().Match<Order>(o => o.Id == 2 && o.TotalCents == 1150 && o.DiscountCents == 650 && o.OfferChangeCents == 800 && !o.IsReward);
        (await BalanceAsync(id)).Should().Be(before, "nothing is paid yet");
        await PayAsync(2, 1150);
        LoyaltyBalance after = await BalanceAsync(id);
        after.Ready.Should().Be(before.Ready, "or they could spend them and cancel the switch");
        after.Coming.Should().Be(before.Coming + 60 + 115);
        Text(await kim.GetStringAsync("/Orders")).Should().Contain("Reward taken off: A free bake").And.NotContain("1 × Reward taken off", "it isn't something they get");

        // The first order can't go back on its own, and cancelling the switch undoes all of it.
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Refund&id=1");
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync(o => o.Id == 1))).PaymentStatus.Should().Be(PaymentStatuses.Paid);
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Refund&id=2");
        (await BalanceAsync(id)).Should().Be(before);
        await owner.PostEmptyFormAsync("/Owner/Orders", "/Owner/Orders?handler=Refund&id=1");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync(o => o.PaymentStatus == PaymentStatuses.Refunded))).Should().Be(2);
        (await MineAsync()).TimesUsed.Should().Be(0);
    }

    [Test]
    public async Task ARewardComesBackWhenItsOrderIsRefundedBeforeTheSwitch()
    {
        (HttpClient kim, _) = await WithAFreeCookiesRollAsync();
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode { Code = "SAVE25", PercentOff = 25, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        await kim.AddToCartAsync(roll, 2);
        await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date, ["PromoCode"] = "SAVE25", ["SwitchOffer"] = "true" }, "/Cart?handler=Checkout");
        await PayAsync(2, 1150);

        // From Stripe's own site, which doesn't know the order they have to go in.
        foreach ((int id, int used) in new[] { (1, 1), (2, 0) })
        {
            await factory.WithDbAsync(async db =>
            {
                await db.Orders.Where(o => o.Id == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Refunded));
                await Loyalty.SyncOrderAsync(db, id, DateTimeOffset.UtcNow);
                await db.SaveChangesAsync();
            });
            (await MineAsync()).TimesUsed.Should().Be(used);
        }
    }

    [Test]
    public async Task AGuestCanSwitchToACodeThatCoversOnlyTheNewBakes()
    {
        const string guestId = "guest-switch";
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode { Code = "OLD5", AmountOffCents = 500, CreatedAt = DateTimeOffset.UtcNow });
            db.PromoCodes.Add(new PromoCode { Code = "NEW10", AmountOffCents = 1000, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        var guest = new GuestDetails("Sam", "sam@example.com");
        async Task<Order> OrderAsync(string code, bool switchOffer)
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<PickupOrders>().CreateAsync(
                guestId, DateOnly.Parse(Date), new Dictionary<int, int> { [roll] = 2 }, null, code, guest: guest, switchOffer: switchOffer);
        }

        await OrderAsync("OLD5", false);
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid)));
        Order second = await OrderAsync("NEW10", true);

        second.TotalCents.Should().Be(500, "10 of bakes, 5 paid back, 10 off");
    }

    [Test]
    public async Task AFreeRollCountsWhatWasOrderedBefore()
    {
        await SetUpProgramAsync();
        int cookies = await factory.SeedProductAsync("Cookies", 800);
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 60);
        await kim.AddToCartAsync(roll, 2);
        await CheckoutAsync(kim);
        await PayAsync(1, 1000);
        await kim.AddToCartAsync(cookies, 2);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());
        await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date }, $"/Cart?handler=Reward&rewardId={reward}");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Classic Roll, $5.00, from your earlier order");
        await CheckoutAsync(kim, (await MineAsync()).Code);
        (await LastOrderAsync()).Should().Match<Order>(o => o.IsReward && o.DiscountCents == 500 && o.TotalCents == 1100);
    }

    [Test]
    public async Task TheOwnerSetsOneFreeRollAndSeesWhatItCosts()
    {
        Text(await owner.GetStringAsync(Page)).Should().Contain("Spend $50.00, get 250 crumbs, get a free bake.").And.Contain("Fill in what your bakes cost");
        await factory.WithDbAsync(db => db.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.UnitCostCents, 200)));
        string example = Text(await owner.GetStringAsync($"{Page}?handler=Example&Setup.PointsPerDollar=10&Setup.RewardPoints=250&Setup.PointsName=stars"));
        example.Should().Contain("Spend $25.00, get 250 stars").And.Contain("$15.00").And.Contain("−$2.00").And.Contain("$13.00").And.NotContain("<html");
        Text(await owner.GetStringAsync($"{Page}?handler=Example&Setup.PointsPerDollar=0&Setup.RewardPoints=250")).Should().Contain("Fill in both numbers");
        (await factory.CreateBrowser().GetAsync($"{Page}?handler=Example")).StatusCode.Should().NotBe(HttpStatusCode.OK);

        await UseRewardAsync(new LoyaltyReward { PercentOff = 10, Points = 5 });
        await SetUpProgramAsync();
        int id = (await factory.QueryDbAsync(db => db.LoyaltyRewards.SingleAsync())).Id;
        await SetUpProgramAsync();
        LoyaltyReward roll = await factory.QueryDbAsync(db => db.LoyaltyRewards.SingleAsync());
        roll.Should().BeEquivalentTo(new { Id = id, Points = 60, FreeQuantity = 1, DisplayName = "A free bake" }, "saving again changes the same reward");
    }

    [Test]
    public async Task HalfFilledFormsAreNotSaved()
    {
        (await PostAsync("Setup", "Setup", ("Name", "Club"), ("PointsPerDollar", "5"))).Should().Contain("Enter how many points a free bake takes.");
        (await SetUpProgramAsync(("ExpireAfterMonths", "900"))).Should().Contain("Enter 1 to 60 months");
        (await factory.QueryDbAsync(db => db.LoyaltyRewards.AnyAsync())).Should().BeFalse();
        (await factory.QueryDbAsync(db => db.LoyaltyPrograms.AnyAsync())).Should().BeFalse();
    }
}
