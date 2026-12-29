using System.Net;
using System.Text;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Order = AirbaseBakery.Core.Models.Order;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Several orders for one pickup date share one offer, so cancelling or paying them in any order must still add up.</summary>
public class OneDateManyOrdersTests
{
    private static readonly DateOnly Date = StoreFactory.OpenPickupDate;
    private FakeEmail email = null!;
    private FakeStripe stripe = null!;
    private StoreFactory factory = null!;
    private HttpClient client = null!;
    private string? file;
    private string kim = null!;
    private int roll, cookies, mini, events;

    [SetUp]
    public Task SetUp() => StartAsync(onDisk: false);

    private async Task StartAsync(bool onDisk)
    {
        (email, stripe, events) = (new FakeEmail(), FakeStripe.Accepting(), 0);
        file = onDisk ? Path.Combine(TestContext.CurrentContext.WorkDirectory, $"orders-{Guid.NewGuid():N}.db") : null;
        factory = new StoreFactory(FakeStripe.Settings(), file, stripe, email);
        roll = await factory.SeedProductAsync("Classic Roll", 500);
        cookies = await factory.SeedProductAsync("Cookies", 800);
        mini = await factory.SeedProductAsync("Mini Roll", 300);
        await factory.WithDbAsync(async db =>
        {
            db.LoyaltyPrograms.Add(new LoyaltyProgram { IsOn = true, StartedAt = DateTimeOffset.UtcNow.AddYears(-1), PointsPerDollar = 10 });
            db.LoyaltyRewards.Add(new LoyaltyReward { Points = 60, FreeQuantity = 1, Title = LoyaltyReward.FreeBake });
            db.PromoCodes.Add(new PromoCode { Code = "SAVE20", PercentOff = 20, CreatedAt = DateTimeOffset.UtcNow });
            db.PromoCodes.Add(new PromoCode { Code = "FIVE", AmountOffCents = 500, MinimumCents = 1000, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            await db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.FreeRefundDeadlineDate, Date));
        });
        client = factory.CreateBrowser();
        await client.RegisterAsync("kim@example.com");
        kim = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "kim@example.com").Select(u => u.Id).SingleAsync());
    }

    [TearDown]
    public void TearDown()
    {
        client.Dispose();
        factory.Dispose();
        stripe.Dispose();
        if (file is not null)
        {
            File.Delete(file);
        }
    }

    private async Task<T> UseAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider);
    }

    private Task GiveAsync(int points, DateOnly? on = null) => factory.WithDbAsync(async db =>
    {
        db.LoyaltyEntries.Add(new LoyaltyEntry { UserId = kim, Points = points, Note = "Gift", At = DateTimeOffset.UtcNow, SpendableOn = on ?? new DateOnly(2020, 1, 1) });
        await db.SaveChangesAsync();
    });

    private Task<string> FreeRollAsync() => UseAsync(async s => (await s.GetRequiredService<Loyalty>().TakeAsync(kim, 1, 1, [])).Code);

    private Task<Order> StartOrderAsync(int bake, int quantity, string? code = null, bool switchOffer = false) => UseAsync(async s =>
    {
        var orders = s.GetRequiredService<PickupOrders>();
        Order order = await orders.CreateAsync(kim, Date, new Dictionary<int, int> { [bake] = quantity }, null, code, switchOffer: switchOffer);
        if (order.TotalCents == 0)
        {
            await s.GetRequiredService<StripeWebhook>().ConfirmFreeAsync(order.Id);
        }
        else
        {
            await orders.AttachPaymentIntentAsync(order, (await s.GetRequiredService<StripePaymentIntents>().CreateAsync(order)).Id);
        }

        return order;
    });

    private async Task<Order> BuyAsync(int bake, int quantity, string? code = null, bool switchOffer = false)
    {
        Order order = await StartOrderAsync(bake, quantity, code, switchOffer);
        if (order.TotalCents > 0)
        {
            await PayAsync(order.Id, order.TotalCents);
        }

        return order;
    }

    private async Task PayAsync(int id, long cents)
    {
        stripe.Intents[$"pi_fake_{id}"].Status = "succeeded";
        (await SendAsync(StripePayloads.PaymentIntentEvent($"evt_{++events}", "payment_intent.succeeded", $"pi_fake_{id}", (int)cents))).Should().Be(HttpStatusCode.OK);
    }

    private async Task<HttpStatusCode> SendAsync(string payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/stripe/webhook") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        request.Headers.Add("Stripe-Signature", FakeStripe.Sign(payload));
        try
        {
            return (await factory.CreateBrowser().SendAsync(request)).StatusCode;
        }
        catch (InvalidOperationException)
        {
            return HttpStatusCode.InternalServerError; // the test server passes the error on instead of answering 500
        }
    }

    private Task<RefundResult> CancelAsync(int id) =>
        UseAsync(s => s.GetRequiredService<StripeRefunds>().RefundOrderAsync(id, StripeRefunds.ByCustomer, requestingCustomerId: kim));

    private Task<List<Order>> OrdersAsync() => factory.QueryDbAsync(db => db.Orders.AsNoTracking().Include(o => o.Items).OrderBy(o => o.Id).ToListAsync());

    [TestCase("switch")]
    [TestCase("cheaper bake")]
    public async Task CancellingAnOrderClosesTheCheckoutThatWasPricedWithIt(string second)
    {
        await GiveAsync(60);
        Order first = await BuyAsync(cookies, 2, await FreeRollAsync());
        Order next = second == "switch" ? await StartOrderAsync(roll, 2, "SAVE20", switchOffer: true) : await StartOrderAsync(mini, 1);
        next.OfferChangeCents.Should().BePositive();

        (await CancelAsync(first.Id)).Succeeded.Should().BeTrue();

        (await OrdersAsync()).Select(o => o.PaymentStatus).Should().Equal(PaymentStatuses.Refunded, PaymentStatuses.Expired);
        stripe.Intents[$"pi_fake_{next.Id}"].Status.Should().Be("canceled");
    }

    [Test]
    public async Task AnOrderCantBeCancelledWhileOnePricedWithItIsBeingPaid()
    {
        await BuyAsync(cookies, 6, "FIVE");
        Order next = await StartOrderAsync(roll, 3, "SAVE20", switchOffer: true);
        stripe.Intents[$"pi_fake_{next.Id}"].Status = "succeeded"; // Stripe has the money, but its message isn't here yet

        RefundResult result = await CancelAsync(1);

        result.Succeeded.Should().BeFalse();
        result.Message.Should().Contain("being paid for right now");
        (await OrdersAsync()).Select(o => o.PaymentStatus).Should().Equal(PaymentStatuses.Paid, PaymentStatuses.Pending);
    }

    [Test]
    public async Task AnOrderWithTheFreeBakeCantGoBeforeALaterOne()
    {
        await GiveAsync(60);
        await BuyAsync(cookies, 1, await FreeRollAsync()); // free
        await BuyAsync(mini, 1); // 3, and 5 because this one is free now
        await BuyAsync(roll, 1); // 5

        (await CancelAsync(2)).Message.Should().Contain("Cancel #3 first");
        (await CancelAsync(3)).Succeeded.Should().BeTrue();
        (await CancelAsync(2)).Succeeded.Should().BeTrue();
        (await OrdersAsync()).Where(o => o.PaymentStatus == PaymentStatuses.Paid).Sum(o => o.TotalCents).Should().Be(0, "only the free one is left");
    }

    [Test]
    public async Task ALaterOrderThatChangesNothingIsNotInTheWay()
    {
        await GiveAsync(60);
        await BuyAsync(mini, 1, await FreeRollAsync());
        await BuyAsync(roll, 1);
        await BuyAsync(cookies, 1);

        (await CancelAsync(2)).Succeeded.Should().BeTrue();
    }

    [Test]
    public async Task CallingADayOffRefundsEveryoneInOneGo()
    {
        await BuyAsync(roll, 2, "FIVE");
        await BuyAsync(roll, 6, "SAVE20", switchOffer: true);

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostEmptyFormAsync("/Owner/PickupDates", $"/Owner/PickupDates?handler=CallOff&date={Date:yyyy-MM-dd}&reason=ill");

        (await OrdersAsync()).Should().OnlyContain(o => o.PaymentStatus == PaymentStatuses.Refunded);
    }

    [Test]
    public async Task OnlyOneCheckoutStaysOpenWhenSeveralStartAtOnce()
    {
        TearDown();
        await StartAsync(onDisk: true);
        await client.AddToCartAsync(roll, 2);
        string token = await client.TokenAsync("/Cart");
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => client.PostAsync("/Cart?handler=Checkout", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["PickupDate"] = Date.ToString("yyyy-MM-dd"),
            ["__RequestVerificationToken"] = token
        })))));

        List<Order> orders = await OrdersAsync();
        orders.Count(o => o.PaymentStatus == PaymentStatuses.Pending).Should().BeLessThanOrEqualTo(1);
        orders.Where(o => o.PaymentStatus == PaymentStatuses.Expired && o.StripePaymentIntentId is not null)
            .Should().OnlyContain(o => stripe.Intents[o.StripePaymentIntentId!].Status == "canceled");
    }

    [Test]
    public async Task APaymentIsNotOpenedForAnOrderThatWasReplaced()
    {
        await StartOrderAsync(roll, 2);
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Expired).SetProperty(o => o.StripePaymentIntentId, (string?)null)));
        using IServiceScope scope = factory.Services.CreateScope();
        Order order = (await OrdersAsync())[0];

        (await scope.ServiceProvider.GetRequiredService<PickupOrders>().AttachPaymentIntentAsync(order, "pi_late")).Should().BeFalse("its payment has to be closed");
    }

    [Test]
    public async Task APartRefundThatArrivesBeforeItsPaymentIsNotLost()
    {
        await StartOrderAsync(roll, 2);
        string refund = StripePayloads.RefundEvent("evt_refund", "pi_fake_1", 300).Replace("\"refunded\":true", "\"refunded\":false");
        (await SendAsync(refund)).Should().Be(HttpStatusCode.InternalServerError, "Stripe sends it again then");
        await PayAsync(1, 1000);
        await SendAsync(refund);

        (await OrdersAsync())[0].RefundedCents.Should().Be(300);
    }

    [Test]
    public async Task PointsFromASwitchedRewardSurviveALongGap()
    {
        await factory.WithDbAsync(db => db.LoyaltyPrograms.ExecuteUpdateAsync(s => s.SetProperty(p => p.ExpireAfterMonths, 6)));
        await GiveAsync(60, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2));
        await BuyAsync(roll, 1, await FreeRollAsync());
        await BuyAsync(roll, 2, "SAVE20", switchOffer: true);

        List<LoyaltyEntry> entries = await factory.QueryDbAsync(db => db.LoyaltyEntries.AsNoTracking().ToListAsync());
        LoyaltyBalance.Of(entries, 6, Date.AddDays(1)).Ready.Should().Be(180, "60 come back and the order earns 120");
    }

    [Test]
    public async Task NoPointsAreSpentWhenTheirEmailAlreadyUsedAnOffer()
    {
        await GiveAsync(60);
        await UseAsync(s => s.GetRequiredService<PickupOrders>().CreateAsync("guest:abc", Date, new Dictionary<int, int> { [roll] = 2 }, null, "FIVE", guest: new GuestDetails("Kim", "kim@example.com")));
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid)));
        await client.AddToCartAsync(roll, 2);

        await client.PostFormAsync("/Cart", new() { ["PickupDate"] = $"{Date:yyyy-MM-dd}" }, "/Cart?handler=Reward&rewardId=1&count=1");

        (await UseAsync(s => s.GetRequiredService<Loyalty>().BalanceAsync(kim))).Ready.Should().Be(60);
        WebUtility.HtmlDecode(await client.GetStringAsync("/Cart")).Should().Contain("you already used one for");
    }

    [Test]
    public async Task AnOfferChargeIsNotABake()
    {
        await GiveAsync(60);
        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.MaxTotalRolls, 4)));
        await BuyAsync(cookies, 2, await FreeRollAsync());
        (await BuyAsync(mini, 1)).OfferChangeCents.Should().BePositive();

        (await UseAsync(s => s.GetRequiredService<PickupScheduleService>().GetPickupDayAsync(Date)))!.TotalRemaining.Should().Be(1, "3 of 4 are sold");
    }

    [Test]
    public async Task LowerPricesForExtrasDontStopACancellation()
    {
        await GiveAsync(60);
        await factory.WithDbAsync(db => db.Products.Where(p => p.Id == roll).ExecuteUpdateAsync(
            s => s.SetProperty(p => p.RollingPriceStartQuantity, 3).SetProperty(p => p.RollingAdditionalPriceCents, 200)));
        await BuyAsync(roll, 4, await FreeRollAsync());
        Order middle = await BuyAsync(cookies, 1);
        await BuyAsync(cookies, 1);

        (await CancelAsync(middle.Id)).Succeeded.Should().BeTrue();
    }

    [Test]
    public async Task ALimitIsForEachCustomerNotForEachOrder()
    {
        await factory.WithDbAsync(db => db.PickupDayItems.ExecuteUpdateAsync(s => s.SetProperty(i => i.MaxPerOrder, 6)));
        await BuyAsync(roll, 4);

        await FluentActions.Awaiting(() => StartOrderAsync(roll, 3)).Should().ThrowAsync<ArgumentException>().WithMessage("*limited to 6*per customer*you already ordered 4*");
        await BuyAsync(roll, 2);
        await FluentActions.Awaiting(() => StartOrderAsync(roll, 1)).Should().ThrowAsync<ArgumentException>().WithMessage("You already have all the Classic Roll*");
        WebUtility.HtmlDecode(await client.GetStringAsync("/Catalog")).Should().Contain("You have the most you can order").And.NotContain("Sold out");
        (await factory.CreateBrowser().GetStringAsync("/Catalog")).Should().NotContain("You have the most you can order");

        // Not as a guest with the same email either.
        var guest = new GuestDetails("Kim", "KIM@example.com");
        await FluentActions.Awaiting(() => UseAsync(s => s.GetRequiredService<PickupOrders>().CreateAsync(
            Order.GuestPrefix + "2", Date, new Dictionary<int, int> { [roll] = 1 }, null, null, guest: guest))).Should().ThrowAsync<ArgumentException>();
    }

    [Test]
    public async Task WhatTheyOrderedAsAGuestCountsInTheShopOnceTheySignIn()
    {
        await factory.WithDbAsync(db => db.PickupDayItems.ExecuteUpdateAsync(s => s.SetProperty(i => i.MaxPerOrder, 6)));
        string address = await factory.QueryDbAsync(db => db.Users.Where(u => u.Id == kim).Select(u => u.Email!).SingleAsync());
        Order order = await BuyAsync(roll, 6);
        await factory.WithDbAsync(db => db.Orders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(s => s
            .SetProperty(o => o.CustomerId, Order.GuestPrefix + "9").SetProperty(o => o.GuestEmail, address.ToUpper())));

        WebUtility.HtmlDecode(await client.GetStringAsync("/Catalog")).Should().Contain("You have the most you can order");
        (await factory.CreateBrowser().GetStringAsync("/Catalog")).Should().NotContain("You have the most you can order");
    }

    [Test]
    public async Task TheLowerPriceForExtrasCountsWhatTheyAlreadyOrdered()
    {
        await factory.WithDbAsync(db => db.Products.Where(p => p.Id == roll).ExecuteUpdateAsync(
            s => s.SetProperty(p => p.RollingPriceStartQuantity, 6).SetProperty(p => p.RollingAdditionalPriceCents, 300)));
        Order first = await BuyAsync(roll, 4);
        await client.PostFormAsync("/Catalog", new() { ["productId"] = $"{roll}", ["quantity"] = "4", ["pickupDate"] = Format.Iso(Date) }, "/Cart?handler=Add");
        WebUtility.HtmlDecode(await client.GetStringAsync("/Cart")).Should().Contain("2 × $5.00 + 2 × $3.00");

        Order second = await BuyAsync(roll, 4);
        Order third = await BuyAsync(roll, 2);
        (first.TotalCents, second.TotalCents, third.TotalCents).Should().Be((2000, 1600, 600));

        // Nobody keeps the low price by cancelling the ones that got them there.
        (await CancelAsync(first.Id)).Succeeded.Should().BeFalse();
        foreach (Order order in new[] { third, second, first })
        {
            (await CancelAsync(order.Id)).Succeeded.Should().BeTrue();
        }
    }

    /// <summary>An offer is only replaced when they pressed Switch for that very one.</summary>
    [TestCase("move")]
    [TestCase("close")]
    [TestCase("sign in")]
    [TestCase("asked")]
    public async Task AnotherOfferIsOnlyReplacedWhenTheyAskForThat(string how)
    {
        const string other = "2099-01-08";
        string date = Format.Iso(Date), typedFor = how is "move" or "close" ? other : date;
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(new PickupDay { Date = DateOnly.Parse(other), IsPublished = true, Location = "Gate", Items = [new() { ProductId = cookies }] });
            await db.SaveChangesAsync();
        });
        await BuyAsync(cookies, 2, "FIVE");
        HttpClient shopper = how == "sign in" ? factory.CreateBrowser() : client;
        await shopper.PostFormAsync("/Catalog", new() { ["productId"] = $"{cookies}", ["quantity"] = "4", ["pickupDate"] = typedFor }, "/Cart?handler=Add");
        await shopper.PostFormAsync("/Cart", new() { ["PickupDate"] = typedFor, ["PromoCode"] = "SAVE20", ["SwitchOffer"] = how == "asked" ? "true" : "false" }, "/Cart?handler=Promo");

        if (how == "move")
        {
            await shopper.PostFormAsync("/Cart", new() { ["pickupDate"] = other, ["newDate"] = date }, "/Cart?handler=ChangeDate");
        }
        else if (how == "close")
        {
            await factory.WithDbAsync(db => db.PickupDays.Where(d => d.Date == DateOnly.Parse(other)).ExecuteUpdateAsync(s => s.SetProperty(d => d.OrdersClosedManually, true)));
        }
        else if (how == "sign in")
        {
            await shopper.SignInAsync("kim@example.com", StoreFactory.CustomerPassword);
        }

        string page = WebUtility.HtmlDecode(await shopper.GetStringAsync("/Cart"));
        page.Should().Contain(how == "asked" ? "Promo taken off: FIVE" : "You already used FIVE");
        page.Contains("Promo taken off").Should().Be(how == "asked");
    }

    [Test]
    public async Task PayingForAnotherDateIsNotATimeout()
    {
        const string other = "2099-01-08";
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(new PickupDay { Date = DateOnly.Parse(other), IsPublished = true, Location = "Gate", Items = [new() { ProductId = cookies }] });
            await db.SaveChangesAsync();
        });
        string[] dates = [Format.Iso(Date), other];
        foreach (string date in dates)
        {
            await client.PostFormAsync("/Catalog", new() { ["productId"] = $"{cookies}", ["quantity"] = "1", ["pickupDate"] = date }, "/Cart?handler=Add");
        }

        foreach (string date in dates)
        {
            (await client.PostFormAsync("/Cart", new() { ["PickupDate"] = date, ["SeenTotalCents"] = "800" }, "/Cart?handler=Checkout")).Location().Should().StartWith("/Checkout?");
        }

        (await client.GetStringAsync("/Cart")).Should().NotContain("Your checkout timed out");
    }
}
