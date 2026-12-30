using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

/// <summary>What customers' phones show for messages that go out by themselves, until the owner writes her own words.</summary>
public class PhoneWordsStayTheSameTests
{
    private const string Jane = "jane@example.com";
    private const string Day = "Thursday, January 1";

    private FakePhones phones = null!;
    private FakeEmail email = null!;
    private StoreFactory shop = null!;
    private HttpClient browser = null!;
    private FakePhones.Phone phone = null!;
    private string janeId = null!;

    [SetUp]
    public async Task SetUp()
    {
        phones = new FakePhones();
        email = new FakeEmail();
        shop = new StoreFactory(new Dictionary<string, string?>(phones.Settings) { ["Email:Owner"] = "bakery@example.com" }, emailDelivery: email, phones: phones);
        browser = shop.CreateBrowser();
        await browser.RegisterAsync(Jane);
        phone = await phones.TurnOnAsync(browser, "/Identity/Account/Manage/Notifications");
        janeId = await shop.QueryDbAsync(db => db.Users.Where(u => u.Email == Jane).Select(u => u.Id).SingleAsync());
    }

    [TearDown]
    public void TearDown()
    {
        browser.Dispose();
        shop.Dispose();
        phones.Dispose();
    }

    [Test]
    public async Task ConfirmedIsOnlyEmailed()
    {
        int id = await AddOrderAsync();
        await UseAsync(n => n.SendCustomerOrderConfirmationAsync(id, "https://shop.example.com"));
        phone.Shown.Should().BeEmpty("they just paid, so they know");
        email.Sent.Should().Contain(m => m.To == Jane && m.Subject.Contains($"#{id}"));
    }

    [TestCase(0, "today")]
    [TestCase(1, "tomorrow")]
    [TestCase(3, "on Thursday")]
    public async Task Reminder(int daysBefore, string when)
    {
        int id = await AddOrderAsync();
        var choice = new PickupReminderChoice { UserId = janeId, ByEmail = false, ByPhone = true };
        await UseAsync(n => n.SendPickupReminderAsync(id, new ReminderTime(daysBefore, 9 * 60), "https://shop.example.com", choice));
        Shows($"Your pickup is {when}", $"Order #{id}. Tap to see where and when.", Order.PassPath(id, null), $"reminder-{id}");
    }

    [Test]
    public async Task PickupChangedComesOnceForTwoOrders()
    {
        await AddOrderAsync();
        await AddOrderAsync();
        await UseAsync(n => n.SendPickupChangedAsync(StoreFactory.OpenPickupDate));
        Shows("Your pickup details changed", $"{Day}. Tap to see the new details.", "/Orders", $"pickup-{StoreFactory.OpenPickupDate:yyyy-MM-dd}");
    }

    [TestCase(500, 1250, "Your order is cancelled", "Order #{0} for Thursday, January 1. $12.50 is on its way back to you.")]
    [TestCase(500, 0, "Your order is cancelled", "Your bank already gave you the money back for order #{0}.")]
    [TestCase(0, 0, "Your order is cancelled", "Order #{0} was free, so there's nothing to pay back.")]
    public async Task RefundedOrCancelled(int price, long sentBack, string title, string body)
    {
        int id = await AddOrderAsync(price);
        await UseAsync(n => n.SendRefundConfirmationAsync(id, sentBack));
        Shows(title, string.Format(body, id), Order.PassPath(id, null), $"refund-{id}");
    }

    [TestCase(1250)]
    [TestCase(0)]
    public async Task CancellingItThemselvesIsOnlyEmailed(long sentBack)
    {
        int id = await AddOrderAsync();
        await shop.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.RefundedBy, StripeRefunds.ByCustomer)));
        email.Sent.Clear();
        await UseAsync(n => n.SendRefundConfirmationAsync(id, sentBack));
        phone.Shown.Should().BeEmpty();
        email.Sent.Should().ContainSingle(m => m.To == Jane);
    }

    [Test]
    public async Task RefundRefused()
    {
        int id = await AddOrderAsync();
        await UseAsync(async n => { await n.SendRefundRefusedAsync(id); return true; });
        Shows("Your refund didn't go through", $"Order #{id} still stands for now. Your email says more.", Order.PassPath(id, null), null);
    }

    [TestCase(false, null, null, null, "Your request has a price", "Pickup Thursday, January 1. Tap to see it and pay.")]
    [TestCase(true, null, null, null, PrivatePickupInvite.Headline, "Pickup Thursday, January 1. Tap to see it and pay.")]
    [TestCase(true, "Just for you", null, null, "Just for you", "Pickup Thursday, January 1. Tap to see it and pay.")]
    [TestCase(true, "Just for you", "Hi!", "Your rolls", "Hi!", "Your rolls")]
    public async Task ApprovedOrMadeByTheOwner(bool madeByOwner, string? headline, string? ownTitle, string? ownText, string title, string body)
    {
        int id = await AddRequestAsync(r =>
        {
            (r.MadeByOwner, r.EmailHeadline, r.PhoneTitle, r.PhoneText) = (madeByOwner, headline, ownTitle, ownText);
            (r.Status, r.QuoteToken, r.Order) = (CustomRequestStatuses.Quoted, "token", NewOrder(500));
            r.Order.PaymentStatus = PaymentStatuses.Pending;
        });
        await UseAsync(n => n.SendCustomQuoteToCustomerAsync(id, "https://shop.example.com/CustomOrder/token"));
        Shows(title, body, "/CustomOrder/token", null);
    }

    [Test]
    public async Task Declined()
    {
        int id = await AddRequestAsync(r => r.Status = CustomRequestStatuses.Declined);
        await UseAsync(n => n.SendCustomDeclinedToCustomerAsync(id));
        Shows("About your request", "Sorry, I can't make this one. Your email says more.", "/Messages", null);
    }

    [Test]
    public async Task AMessageShowsWhatSheWrote()
    {
        (await browser.PostFormAsync("/Contact", new Dictionary<string, string>
        {
            ["Input.Name"] = "Jane", ["Input.Email"] = Jane, ["Input.Topic"] = "General question", ["Input.Message"] = "Hi"
        }, "/Contact?handler=SendMessage")).Dispose();
        Conversation conversation = await shop.QueryDbAsync(db => db.Conversations.SingleAsync());
        using HttpClient owner = await shop.CreateOwnerBrowserAsync();
        (await owner.PostFormAsync($"/Owner/Messages/{conversation.Id}", new Dictionary<string, string> { ["Body"] = "Hello {{Order}}!" })).Dispose();
        Shows("Message from Airbase Bakery", "Hello {{Order}}!", $"/Messages/{conversation.Token}", null);
    }

    private void Shows(string title, string body, string url, string? tag) =>
        phone.Shown.Should().ContainSingle().Which.Should().Be(new FakePhones.Shown(title, body, url, tag));

    private Order NewOrder(int price) => new()
    {
        CustomerId = janeId, PickupDate = StoreFactory.OpenPickupDate, PaymentStatus = PaymentStatuses.Paid, CreatedAt = DateTimeOffset.UtcNow,
        Items = [new OrderItem { ProductName = "Classic roll", Quantity = 6, UnitPriceCents = price }]
    };

    private Task<int> AddOrderAsync(int price = 500) => shop.QueryDbAsync(async db =>
    {
        Order order = NewOrder(price);
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    });

    private Task<int> AddRequestAsync(Action<CustomRequest> change) => shop.QueryDbAsync(async db =>
    {
        var request = new CustomRequest { CustomerId = janeId, Name = "Jane", Email = Jane, Description = "Rolls", CreatedAt = DateTimeOffset.UtcNow };
        change(request);
        db.CustomRequests.Add(request);
        await db.SaveChangesAsync();
        return request.Id;
    });

    private async Task UseAsync<TResult>(Func<OrderNotifications, Task<TResult>> use)
    {
        using IServiceScope scope = shop.Services.CreateScope();
        await use(scope.ServiceProvider.GetRequiredService<OrderNotifications>());
    }
}
