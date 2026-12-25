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
            ("GiveBackPercent", "8"), ("CountCustomOrders", "true"), .. more
        ]);

    private Task<string> AddRewardAsync(params (string Field, string Value)[] fields) => PostAsync("Reward", "Reward", fields);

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

        (await kim.GetStringAsync("/")).Should().Contain("Crumb Club");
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

    [Test]
    public async Task ARewardIsUsedOnceByItsOwnerAndShowsAsItsOwnCost()
    {
        await SetUpProgramAsync();
        (await AddRewardAsync(("DiscountType", "freebake"), ("FreeQuantity", "1"), ("Title", "A free roll"), ("Points", "60"))).Should().BeEmpty();
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 100);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());

        await kim.PostEmptyFormAsync("/Rewards", $"/Rewards?handler=Claim&id={reward}");
        Text(await kim.GetStringAsync("/Rewards")).Should().Contain("Ready to use").And.Contain("A free roll").And.Contain("20 to go");
        PromoCode mine = await MineAsync();
        (await BalanceAsync(id)).Ready.Should().Be(40);

        // Someone else who has the code can't use it.
        (HttpClient lee, _) = await CustomerAsync("lee@example.com");
        await lee.AddToCartAsync(roll, 2);
        Text(await (await CheckoutAsync(lee, mine.Code)).Content.ReadAsStringAsync()).Should().Contain("reserved for specific customers");

        await kim.AddToCartAsync(roll, 3);
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("Your rewards").And.Contain("Use it");
        (await CheckoutAsync(kim, mine.Code)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        Order order = await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync());
        order.Should().Match<Order>(o => o.IsReward && o.DiscountCents == 500 && o.TotalCents == 1000 && o.PromoName == "A free roll");
        await PayAsync(order.Id, 1000);

        (await MineAsync()).TimesUsed.Should().Be(1);
        await kim.AddToCartAsync(roll, 3);
        Text(await kim.GetStringAsync("/Cart")).Should().NotContain("A free roll");
        Text(await (await CheckoutAsync(kim, mine.Code)).Content.ReadAsStringAsync()).Should().Contain("usage limit");

        string money = Text(await owner.GetStringAsync("/Owner/Financials"));
        money.Should().Contain("Loyalty rewards").And.Contain("\"rewards\":[5]");
        money.Should().NotContain("\"name\":\"Promos & gifts\"");
        Text(await owner.GetStringAsync(Page)).Should().Contain("cost you $5.00");
        Text(await owner.GetStringAsync("/Owner/Promos")).Should().NotContain(mine.Code);
    }

    [Test]
    public async Task TwoCheckoutsAtOnceCantShareAReward()
    {
        await SetUpProgramAsync();
        await AddRewardAsync(("DiscountType", "amount"), ("Value", "5"), ("Points", "50"));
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
        await AddRewardAsync(("DiscountType", "amount"), ("Value", "5"), ("Points", "50"));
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
        await AddRewardAsync(("DiscountType", "freebake"), ("FreeQuantity", "1"), ("Title", "A free roll"), ("Points", "60"));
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
    public async Task StarterRewardsNeedABakeToPriceThemBy()
    {
        await factory.WithDbAsync(db => db.Products.ExecuteUpdateAsync(s => s.SetProperty(p => p.IsAvailable, false)));
        await owner.PostEmptyFormAsync(Page, $"{Page}?handler=Starter");
        (await factory.QueryDbAsync(db => db.LoyaltyRewards.CountAsync())).Should().Be(0);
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
        await AddRewardAsync(("DiscountType", "amount"), ("Value", "5"), ("Points", "50"));
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 50);
        await kim.AddToCartAsync(roll, 2);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());

        // In one press from the cart.
        await kim.PostFormAsync("/Cart", new Dictionary<string, string> { ["PickupDate"] = Date }, $"/Cart?handler=Reward&rewardId={reward}");
        Text(await kim.GetStringAsync("/Cart")).Should().Contain("−$5.00").And.Contain("Take it off");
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
        await AddRewardAsync(("DiscountType", "amount"), ("Value", "5"), ("Points", "50"), ("Minimum", "30"));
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
        await AddRewardAsync(("DiscountType", "percent"), ("Value", "10"), ("Points", "50"));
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
    public async Task ALimitPerCustomerHolds()
    {
        await SetUpProgramAsync();
        await AddRewardAsync(("DiscountType", "percent"), ("Value", "10"), ("Points", "10"), ("MaxPerCustomer", "1"));
        (HttpClient kim, string id) = await CustomerAsync();
        await GiveAsync(id, 100);
        int reward = await factory.QueryDbAsync(db => db.LoyaltyRewards.Select(r => r.Id).SingleAsync());
        await kim.PostEmptyFormAsync("/Rewards", $"/Rewards?handler=Claim&id={reward}");
        await kim.PostEmptyFormAsync("/Rewards", $"/Rewards?handler=Claim&id={reward}");
        (await BalanceAsync(id)).Ready.Should().Be(90);
        Text(await kim.GetStringAsync("/Rewards")).Should().Contain("You've had this one");
    }

    [Test]
    public async Task TheOwnerGivesPointsAndCountsEarlierOrders()
    {
        (HttpClient kim, string id) = await CustomerAsync();
        await kim.AddToCartAsync(roll, 2);
        await CheckoutAsync(kim);
        await PayAsync(1, 1000);
        await SetUpProgramAsync();
        (await BalanceAsync(id)).Coming.Should().Be(0);

        Text(await owner.GetStringAsync($"{Page}?tab=setup")).Should().Contain("1 paid order hasn't");
        await owner.PostEmptyFormAsync($"{Page}?tab=setup", $"{Page}?handler=Past");
        await owner.PostEmptyFormAsync($"{Page}?tab=setup", $"{Page}?handler=Past");
        (await BalanceAsync(id)).Coming.Should().Be(100);

        await owner.PostFormAsync(
            $"{Page}?tab=customers&who={id}", new Dictionary<string, string> { ["Give.Points"] = "25", ["Give.Note"] = "Cash at the gate" }, $"{Page}?handler=Give&who={id}");
        (await BalanceAsync(id)).Ready.Should().Be(25);
        Text(await kim.GetStringAsync("/Rewards")).Should().Contain("Cash at the gate");
        Text(await owner.GetStringAsync($"{Page}?tab=customers&search=kim&who={id}")).Should().Contain("Cash at the gate").And.Contain("kim@example.com");
    }

    [Test]
    public async Task TheCalculatorAndStarterRewardsWork()
    {
        await SetUpProgramAsync();
        string worth = Text(await owner.GetStringAsync($"{Page}?handler=Worth&Reward.DiscountType=freebake&Reward.FreeQuantity=1&Reward.Points=100"));
        worth.Should().Contain("More than you aim for").And.Contain("$10.00").And.Contain("data-use-points=\"600\"").And.NotContain("<html");
        Text(await owner.GetStringAsync($"{Page}?handler=Worth&Reward.DiscountType=freebake")).Should().Contain("Fill in the reward");
        Text(await owner.GetStringAsync($"{Page}?handler=Rate&Setup.PointsPerDollar=10&Setup.GiveBackPercent=8&Setup.PointsName=crumbs"))
            .Should().Contain("200 crumbs").And.Contain("$0.80");

        await owner.PostEmptyFormAsync($"{Page}?tab=setup", $"{Page}?handler=Starter");
        List<LoyaltyReward> rewards = await factory.QueryDbAsync(db => db.LoyaltyRewards.ToListAsync());
        rewards.Should().HaveCount(3).And.OnlyContain(r => r.Points > 0);
        Text(await owner.GetStringAsync(Page)).Should().Contain("A free roll").And.Contain("About right").And.NotContain("Takes too long to earn");
        (await factory.CreateBrowser().GetAsync($"{Page}?handler=Worth")).StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task HalfFilledFormsAreNotSaved()
    {
        (await AddRewardAsync(("DiscountType", "freebake"))).Should().Contain("Enter how many are free.").And.Contain("Enter how many points it takes.");
        (await SetUpProgramAsync(("ExpireAfterMonths", "900"))).Should().Contain("Enter 1 to 60 months");
        (await factory.QueryDbAsync(db => db.LoyaltyRewards.AnyAsync())).Should().BeFalse();
        (await factory.QueryDbAsync(db => db.LoyaltyPrograms.AnyAsync())).Should().BeFalse();
    }
}
