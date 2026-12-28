using System.Net;
using Microsoft.EntityFrameworkCore;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Identity;

[TestFixture]
[Category("Integration")]
public class DashboardAndLabelTests
{
    private static async Task<StoreFactory> WithOrdersAsync()
    {
        var factory = new StoreFactory();
        int roll = await factory.SeedProductAsync();
        await factory.WithDbAsync(async db =>
        {
            db.Users.Add(new IdentityUser { Id = "sam", UserName = "sam@example.com", Email = "sam@example.com" });
            db.CustomerProfiles.Add(new CustomerProfile { UserId = "sam", FullName = "Sam <b>Baker</b>" });
            var request = new CustomRequest { Name = "Guest Gail", Email = "gail@example.com" };
            db.CustomRequests.Add(request);
            await db.SaveChangesAsync();
            db.Orders.AddRange(
                Order("sam", 6, o => { o.DiscountCents = 500; o.PromoCode = "SAVE5"; o.CustomerNotes = "Nut allergy"; }),
                Order(string.Empty, 2, o => { o.IsCustomOrder = true; o.CustomRequestId = request.Id; }),
                Order("sam", 9, o => o.PaymentStatus = PaymentStatuses.Pending),
                Order("sam", 4, o => o.FulfillmentStatus = FulfillmentStatuses.Collected));
            await db.SaveChangesAsync();
        });
        return factory;

        Order Order(string customer, int quantity, Action<Order> change)
        {
            var order = new Order
            {
                CustomerId = customer,
                PickupDate = StoreFactory.OpenPickupDate,
                CreatedAt = DateTimeOffset.UtcNow,
                PaymentStatus = PaymentStatuses.Paid,
                Items = [new OrderItem { ProductId = roll, ProductName = "Tally Roll", Quantity = quantity, UnitPriceCents = 400 }]
            };
            change(order);
            return order;
        }
    }

    [Test]
    public async Task DashboardCountsWhatToBakeAndWhatWasReallyPaid()
    {
        using StoreFactory factory = await WithOrdersAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync("/Owner");

        page.Should()
            .Contain("$43.00", "12 rolls at $4.00, less the $5.00 promo")
            .And.Contain("12 rolls to bake for 3 orders", "unpaid orders aren't baked")
            .And.Contain("1 with a customer note").And.Contain("1 picked up");
    }

    [Test]
    public async Task WhatACustomerAddsToAnOrderIsNotCountedAsAnotherOrder()
    {
        using var factory = new StoreFactory();
        int roll = await factory.SeedProductAsync();
        await factory.WithDbAsync(async db =>
        {
            db.Orders.AddRange(new[] { "sam", "sam", "alex" }.Select(customer => new Order
            {
                CustomerId = customer,
                PickupDate = StoreFactory.OpenPickupDate,
                PaymentStatus = PaymentStatuses.Paid,
                Items = [new OrderItem { ProductId = roll, ProductName = "Tally Roll", Quantity = 6, UnitPriceCents = 400 }]
            }));
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync("/Owner")).Should()
            .Contain("· 2 orders", "Sam's two payments are handed over as one order")
            .And.NotContain("3 orders")
            .And.Contain("18 ordered", "every roll still counts");
        (await owner.GetStringAsync("/Owner/PickupDates")).Should()
            .Contain("2 orders</strong>")
            .And.NotContain("3 orders");
    }

    [Test]
    public async Task LabelsNameEachPaidOrderStillToCollect()
    {
        using StoreFactory factory = await WithOrdersAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string page = await owner.GetStringAsync("/Owner/Labels?date=2099-01-01");

        page.Should()
            .Contain("Guest Gail", "guests with a custom order have no account")
            .And.Contain("Sam &lt;b&gt;Baker&lt;/b&gt;", "names are shown as typed, never as page code")
            .And.Contain("Nut allergy");
        System.Text.RegularExpressions.Regex.Count(page, "class=\"box-label\"").Should().Be(2);
        (await owner.GetStringAsync("/Owner/Orders")).Should().Contain("Guest Gail").And.NotContain("Account unavailable");
    }

    [Test]
    public async Task PrintAllLabelsOpensThePrintWindow()
    {
        using StoreFactory factory = await WithOrdersAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync("/Owner/Orders")).Should().NotContain("Print label");
        (await owner.GetStringAsync("/Owner/Orders?pickupDate=2099-01-01")).Should().Contain("/Owner/Labels?date=2099-01-01&amp;print=true");
        (await owner.GetStringAsync($"{Labels}&print=true")).Should().Contain("data-print-now=\"true\"");
        string all = await owner.GetStringAsync(Labels);
        System.Text.RegularExpressions.Regex.Count(all, "checked=\"checked\"").Should().Be(2);
        all.Should().Contain("data-print-now=\"false\"", "it only prints by itself when a print button brought her here");
    }

    [Test]
    public async Task AnOrderCanBeSplitOverBoxes()
    {
        using StoreFactory factory = await WithOrdersAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await factory.WithDbAsync(async db =>
        {
            Order sams = await db.Orders.Include(o => o.Items).SingleAsync(o => o.CustomerNotes == "Nut allergy");
            sams.GiftName = "Cocoa mix";
            sams.Items.Add(new OrderItem { ProductName = "Cookie Monster", Quantity = 1, UnitPriceCents = 300 });
            await db.SaveChangesAsync();
        });
        Order order = await SamsAsync();
        int roll = order.Items.Single(i => i.ProductName == "Tally Roll").Id, cookie = order.Items.Single(i => i.ProductName == "Cookie Monster").Id;

        // More rolls than were ordered, something from another order, and an empty box.
        await SplitAsync($$"""[[{"id":{{roll}},"quantity":4},{"id":{{cookie}},"quantity":1}],[],[{"id":{{roll}},"quantity":9},{"id":99999,"quantity":2},{"id":0,"quantity":1}]]""");

        (await SamsAsync()).Boxes.Should().BeEquivalentTo(
            new[] { new[] { new PackedItem(roll, 4), new PackedItem(cookie, 1) }, [new PackedItem(roll, 2), new PackedItem(0, 1)] }, o => o.WithStrictOrdering());
        string page = await owner.GetStringAsync(Labels);
        page.Should().Contain("Box 1 of 2").And.Contain("Box 2 of 2").And.Contain("Gift: Cocoa mix").And.NotContain("Not in a box yet:</strong>");
        System.Text.RegularExpressions.Regex.Count(page, "class=\"box-label\"").Should().Be(3);

        await SplitAsync($$"""[[{"id":{{roll}},"quantity":5}]]""");
        WebUtility.HtmlDecode(await owner.GetStringAsync(Labels)).Should().Contain("Not in a box yet:</strong> 1 × Tally Roll, 1 × Cookie Monster, 1 × Gift: Cocoa mix");

        // Everything in one box is the same as not split.
        await SplitAsync($$"""[[{"id":{{roll}},"quantity":6},{"id":{{cookie}},"quantity":1},{"id":0,"quantity":1}]]""");
        (await SamsAsync()).Boxes.Should().BeEmpty();
        (await owner.PostFormAsync(Labels, new Dictionary<string, string> { ["boxes"] = "nonsense" }, $"{Labels}&handler=Boxes&id={order.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        Task<Order> SamsAsync() => factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync(o => o.CustomerNotes == "Nut allergy"));
        async Task SplitAsync(string boxes) =>
            (await owner.PostFormAsync(Labels, new Dictionary<string, string> { ["boxes"] = boxes }, $"{Labels}&handler=Boxes&id={order.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    private const string Labels = "/Owner/Labels?date=2099-01-01";

    [Test]
    public async Task CustomersCannotOpenLabels()
    {
        using StoreFactory factory = await WithOrdersAsync();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("nosy@example.com");
        (await customer.GetAsync("/Owner/Labels?date=2099-01-01")).Location().Should().Contain("AccessDenied");
    }
}
