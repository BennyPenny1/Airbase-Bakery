using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Owner")]
public class OwnerOrderTests
{
    private const string PickupPage = "/Owner/Orders?pickupDate=2099-01-01";

    private static async Task<(int OrderId, int ItemId)> SeedPaidOrderAsync(StoreFactory factory, bool isCustom = false)
    {
        int orderId = 0, itemId = 0;
        await factory.WithDbAsync(async db =>
        {
            var order = new Order
            {
                CustomerId = "x", PaymentStatus = PaymentStatuses.Paid, PickupDate = new DateOnly(2099, 1, 1), IsCustomOrder = isCustom,
                Items = [new OrderItem { ProductName = "Roll", Quantity = 2, UnitPriceCents = 425, },]
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            (orderId, itemId) = (order.Id, order.Items.Single().Id);
        });
        return (orderId, itemId);
    }

    private static Task<HttpResponseMessage> SetStatusAsync(HttpClient client, int orderId, string status) =>
        client.PostEmptyFormAsync("/Owner/Orders", $"/Owner/Orders?handler=Status&id={orderId}&status={status}");

    [Test]
    public async Task ACheckoutNobodyPaidForIsNotAnOrder()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await factory.WithDbAsync(async db =>
        {
            foreach (string status in new[] { PaymentStatuses.Paid, PaymentStatuses.Pending, PaymentStatuses.Expired })
            {
                db.Orders.Add(new Order
                {
                    CustomerId = status, PaymentStatus = status, PickupDate = StoreFactory.OpenPickupDate, CreatedAt = DateTimeOffset.UtcNow,
                    Items = [new OrderItem { ProductName = $"{status} roll", Quantity = 1, UnitPriceCents = 400 }]
                });
            }

            await db.SaveChangesAsync();
        });

        (await owner.GetStringAsync("/Owner/Orders?tab=all")).Should()
            .Contain($"{PaymentStatuses.Paid} roll").And.NotContain($"{PaymentStatuses.Pending} roll").And.NotContain($"{PaymentStatuses.Expired} roll");
    }

    [Test]
    public async Task PaidOrderIsListedWithItsTotalAndNextAction()
    {
        using var factory = new StoreFactory();
        (int orderId, _) = await SeedPaidOrderAsync(factory);
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        (await client.GetStringAsync("/Owner/Orders")).Should()
            .Contain($">#{orderId}<")
            .And.Contain("$8.50")
            .And.NotContain("&amp;status=", "nobody can pick it up yet");

        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.PickupDate, new DateOnly(2020, 1, 1))));
        (await client.GetStringAsync("/Owner/Orders")).Should()
            .Contain("id=" + orderId + "&amp;status=Collected").And.Contain("id=" + orderId + "&amp;status=NoShow");
    }

    [Test]
    public async Task UnpaidOrdersAreNotListedForPreparation()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(
                new Order
                {
                    CustomerId = "x", PaymentStatus = PaymentStatuses.Pending, PickupDate = new DateOnly(2099, 1, 1),
                    Items = [new OrderItem { ProductName = "Unpaid roll", Quantity = 1, UnitPriceCents = 425, },]
                });
            await db.SaveChangesAsync();
        });
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        (await client.GetStringAsync("/Owner/Orders")).Should().NotContain("Unpaid roll");
    }

    [Test]
    public async Task OwnerFindsAnyOrderByNumberNameOrEmail()
    {
        using var factory = new StoreFactory();
        (int orderId, _) = await SeedPaidOrderAsync(factory);
        await factory.WithDbAsync(async db =>
        {
            db.CustomerProfiles.Add(new CustomerProfile { UserId = "x", FullName = "Dana Flyer" });
            db.Orders.AddRange(Enumerable.Range(0, AirbaseBakery.UI.Pages.Owner.OrdersModel.HistoryLimit).Select(_ => new Order
            {
                CustomerId = "y", PaymentStatus = PaymentStatuses.Paid, PickupDate = new DateOnly(2099, 1, 1),
                Items = [new OrderItem { ProductName = "Roll", Quantity = 1, UnitPriceCents = 425 }]
            }));
            await db.SaveChangesAsync();
        });
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        string card = $"id=\"order-{orderId}\"";

        string history = await client.GetStringAsync("/Owner/Orders?tab=all");
        history.Should().NotContain(card).And.Contain("Showing the latest 200");
        (await client.GetStringAsync("/Owner/Orders?tab=all&q=dana")).Should().Contain(card).And.NotContain("Showing the latest");
        (await client.GetStringAsync($"/Owner/Orders?tab=all&q=%23{orderId}")).Should().Contain(card);
        (await client.GetStringAsync("/Owner/Orders?tab=all&q=nobody")).Should().Contain("No orders match that.");
    }

    [Test]
    public async Task OwnerMarksAnOrderPickedUp()
    {
        using var factory = new StoreFactory();
        (int orderId, _) = await SeedPaidOrderAsync(factory);
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        (await client.GetStringAsync("/Owner/Orders")).Should().NotContain("tell the customer").And.NotContain(">Picked up<", "the pickup date hasn't come yet");
        (await SetStatusAsync(client, orderId, "Ready")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "orders aren't marked ready any more");

        await SetStatusAsync(client, orderId, "Collected");
        (await client.GetStringAsync("/Owner/Orders")).Should().Contain("1 of 1 done").And.Contain("Not picked up after all");
    }

    [Test]
    public async Task EveryStepOpensOnTheNextDateWithOrdersToHandOver()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        (await client.GetStringAsync("/Owner/Orders")).Should().Contain("No pickup dates yet.");

        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(new PickupDay { Date = new DateOnly(2098, 12, 1), Title = "Nobody ordered yet" });
            db.Orders.AddRange(
                On(new DateOnly(2099, 1, 1), "First Roll", FulfillmentStatuses.Pending),
                On(new DateOnly(2099, 2, 1), "Later Roll", FulfillmentStatuses.Pending),
                On(new DateOnly(2098, 11, 1), "Finished Roll", FulfillmentStatuses.Collected),
                On(new DateOnly(2020, 1, 1), "Late Roll", FulfillmentStatuses.Pending));
            await db.SaveChangesAsync();
        });

        string orders = await client.GetStringAsync("/Owner/Orders");
        orders.Should().Contain("First Roll")
            .And.NotContain("Later Roll").And.NotContain("Finished Roll").And.NotContain("Late Roll")
            .And.Contain("1 order from an earlier date is still open");
        foreach (string page in new[] { "/Owner/Planner", "/Owner/VerifyOrder" })
        {
            (await client.GetStringAsync(page)).Should().Contain("<option value=\"2099-01-01\" selected=\"selected\">", page);
        }

        (await client.GetStringAsync("/Owner/Orders?pickupDate=2099-02-01")).Should().Contain("Later Roll").And.NotContain("First Roll")
            .And.Contain("/Owner/Planner?date=2099-02-01").And.Contain("/Owner/Labels?date=2099-02-01").And.MatchRegex("aria-current=\"page\"[^>]*><span>All orders");
        (await client.GetStringAsync("/Owner/Planner?date=2020-01-01")).Should().Contain("<option value=\"2020-01-01\" selected=\"selected\">", "a day with only custom orders can still be opened once it has passed");

        static Order On(DateOnly date, string bake, string status) => new()
        {
            CustomerId = "x", PaymentStatus = PaymentStatuses.Paid, PickupDate = date, FulfillmentStatus = status,
            Items = [new OrderItem { ProductName = bake, Quantity = 2, UnitPriceCents = 425 }]
        };
    }

    [Test]
    public async Task UnknownFulfillmentStatusIsRejected()
    {
        using var factory = new StoreFactory();
        (int orderId, _) = await SeedPaidOrderAsync(factory);
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage response = await SetStatusAsync(client, orderId, "Bogus");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task PickupDayPageListsThatDaysPaidOrders()
    {
        using var factory = new StoreFactory();
        (int orderId, _) = await SeedPaidOrderAsync(factory);
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        (await client.GetStringAsync("/Owner/Calendar?handler=Events&start=2099-01-01&end=2099-02-01")).Should()
            .Contain(PickupPage);
        (await client.GetStringAsync(PickupPage)).Should().Contain($">#{orderId}<");
        (await client.GetStringAsync("/Owner/Orders?pickupDate=2099-01-02")).Should()
            .Contain("No paid pickups on this day.");
    }

    [Test]
    public async Task UndoingACollectedOrderReturnsToThePickupDay()
    {
        using var factory = new StoreFactory();
        (int orderId, _) = await SeedPaidOrderAsync(factory);
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await SetStatusAsync(client, orderId, "Collected");
        (await client.GetStringAsync(PickupPage)).Should().Contain("Not picked up after all");

        using HttpResponseMessage restored = await client.PostEmptyFormAsync(
            PickupPage,
            $"/Owner/Orders?handler=Status&id={orderId}&status=Pending&pickupDate=2099-01-01");

        restored.Headers.Location?.OriginalString.Should().Be(PickupPage);
        (await factory.QueryDbAsync(db => db.Orders.SingleAsync())).FulfillmentStatus.Should()
            .NotBe(FulfillmentStatuses.Collected);
    }

    [Test]
    public async Task RetryingAFailedOrderEmailKeepsTheErrorUntilDeliveryWorksThenClearsIt()
    {
        var email = new FakeEmail { Fail = true, };
        using var factory = new StoreFactory(
            new Dictionary<string, string?> { ["Email:Owner"] = "owner@example.com", },
            emailDelivery: email);
        (int orderId, _) = await SeedPaidOrderAsync(factory, isCustom: true);
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        string retry = $"/Owner/Orders?handler=Retry&id={orderId}";

        await client.PostEmptyFormAsync("/Owner/Orders", retry);
        Order failed = await factory.QueryDbAsync(db => db.Orders.SingleAsync());
        failed.NotificationSentAt.Should().BeNull();
        failed.NotificationError.Should().NotBeNullOrEmpty();
        (await client.GetStringAsync("/Owner/Orders")).Should().Contain("Send it again");

        email.Fail = false;
        await client.PostEmptyFormAsync("/Owner/Orders", retry);

        Order sent = await factory.QueryDbAsync(db => db.Orders.SingleAsync());
        sent.NotificationSentAt.Should().NotBeNull();
        sent.NotificationError.Should().BeNull();
        sent.NotificationAttempts.Should().Be(2);
        email.Sent.Should().ContainSingle().Which.Subject.Should().Contain($"#{orderId}");
        (await client.GetStringAsync("/Owner/Orders")).Should().NotContain("Send it again");
    }

    [Test]
    public async Task RetryingTheEmailOfAnUnpaidOrderIsRefused()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(
            new Dictionary<string, string?> { ["Email:Owner"] = "owner@example.com", },
            emailDelivery: email);
        int orderId = 0;
        await factory.WithDbAsync(async db =>
        {
            var order = new Order
            {
                CustomerId = "x", PickupDate = new DateOnly(2099, 1, 1),
                Items = [new OrderItem { ProductName = "Roll", Quantity = 1, UnitPriceCents = 425, },],
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        });
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage response = await client.PostEmptyFormAsync(
            "/Owner/Orders",
            $"/Owner/Orders?handler=Retry&id={orderId}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task RecordingABakeCostUpdatesTheOrderAndFinancials()
    {
        using var factory = new StoreFactory();
        (int orderId, int itemId) = await SeedPaidOrderAsync(factory);
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await SetStatusAsync(client, orderId, "Collected");

        using HttpResponseMessage saved = await client.PostFormAsync(
            PickupPage,
            new Dictionary<string, string> { [$"costs[{itemId}]"] = "1.25", },
            $"/Owner/Orders?handler=OrderCost&id={orderId}&pickupDate=2099-01-01");

        saved.Location().Should().Be(PickupPage);
        (await factory.QueryDbAsync(db => db.OrderItems.SingleAsync())).UnitCostCents.Should().Be(125);
        (await client.GetStringAsync("/Owner/Financials")).Should().Contain("$6.00", "$8.50 sales less 2 x $1.25");
    }

    [Test]
    public async Task OwnerReviewsAndHandlesCustomRequests()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(
                new CustomRequest { Name = "Guest", Email = "guest@example.com", Description = "<cake>", });
            await db.SaveChangesAsync();
        });
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        (await client.GetStringAsync("/Owner/CustomRequests")).Should()
            .Contain("guest@example.com")
            .And.Contain("&lt;cake&gt;");
        int id = await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.Id).SingleAsync());

        await client.PostFormAsync(
            "/Owner/CustomRequests",
            new Dictionary<string, string>
            {
                ["requestId"] = id.ToString(),
                ["declineMessage"] = "Booked up that weekend."
            },
            "/Owner/CustomRequests?handler=Decline");

        (await client.GetStringAsync("/Owner/CustomRequests")).Should().Contain("all caught up");
        (await client.GetStringAsync("/Owner/CustomRequests?tab=closed")).Should().Contain("guest@example.com");
        (await client.GetStringAsync("/Owner/Orders")).Should()
            .NotContain("guest@example.com", "requests have their own page");
    }

    [Test]
    public async Task BlockingOverlappingRangesClosesEachDayOnce()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        await BlockAsync(client, "2099-01-02", "2099-01-04");
        await BlockAsync(client, "2099-01-03");

        List<BlockedDate> blocked =
            await factory.QueryDbAsync(db => db.BlockedDates.OrderBy(d => d.Date).ToListAsync());
        blocked.Select(d => d.Date)
            .Should()
            .Equal(new DateOnly(2099, 1, 2), new DateOnly(2099, 1, 3), new DateOnly(2099, 1, 4));
    }

    [Test]
    public async Task ReopeningADayRemovesOnlyThatDay()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();
        await BlockAsync(client, "2099-01-02", "2099-01-04");
        BlockedDate first = await factory.QueryDbAsync(db => db.BlockedDates.OrderBy(d => d.Date).FirstAsync());

        await client.PostEmptyFormAsync("/Owner/Calendar", $"/Owner/Calendar?handler=Reopen&id={first.Id}");

        (await factory.QueryDbAsync(db => db.BlockedDates.Select(d => d.Date).ToListAsync())).Should()
            .BeEquivalentTo([new DateOnly(2099, 1, 3), new DateOnly(2099, 1, 4),]);
    }

    private static Task<HttpResponseMessage> BlockAsync(HttpClient client, string from, string? to = null)
    {
        var fields = new Dictionary<string, string> { ["From"] = from, };
        if (to is not null)
        {
            fields["To"] = to;
        }

        return client.PostFormAsync("/Owner/Calendar", fields, "/Owner/Calendar?handler=Block");
    }
}
