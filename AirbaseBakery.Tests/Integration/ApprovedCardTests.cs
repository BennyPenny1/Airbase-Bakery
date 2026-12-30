using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

/// <summary>A signed-in customer is told on every page that a request is approved, until they look at it or close it.</summary>
[Category("Integration")]
[Category("Customer")]
public class ApprovedCardTests
{
    private const string Mine = "mine@example.com";
    private const string Title = "Your private pickup is approved";
    private const string First = "first-link";
    private static readonly DateOnly Pickup = new(2099, 1, 6);

    private static Task ApproveAsync(StoreFactory app, string token, DateOnly? payBy = null, string type = CustomRequestTypes.CustomDate, bool withAccount = true) =>
        app.WithDbAsync(async db =>
        {
            string? userId = withAccount ? await db.Users.Where(u => u.Email == Mine).Select(u => u.Id).SingleAsync() : null;
            var order = new Order { CustomerId = userId ?? Order.GuestPrefix + Mine, PickupDate = Pickup, IsCustomOrder = true, PaymentStatus = PaymentStatuses.Pending, FulfillmentStatus = FulfillmentStatuses.Pending };
            db.CustomRequests.Add(new CustomRequest
            {
                Name = "Riley", Email = Mine, CustomerId = userId, RequestType = type, Status = CustomRequestStatuses.Quoted,
                QuoteToken = token, PaymentCutoffDate = payBy ?? new DateOnly(2099, 1, 2), Order = order
            });
            await db.SaveChangesAsync();
        });

    private static Task<HttpResponseMessage> CloseAsync(HttpClient browser, string token, string returnUrl = "/About") =>
        browser.PostFormAsync("/Contact", new Dictionary<string, string> { ["returnUrl"] = returnUrl }, $"/CustomOrder/{token}?handler=Seen");

    [Test]
    public async Task ItShowsToThatCustomerOnlyUntilTheyCloseIt()
    {
        using var app = new StoreFactory();
        using HttpClient customer = await app.CreateCustomerBrowserAsync(Mine);
        using HttpClient other = await app.CreateCustomerBrowserAsync();
        using HttpClient owner = await app.CreateOwnerBrowserAsync();
        await ApproveAsync(app, First);

        string home = WebUtility.HtmlDecode(await customer.GetStringAsync("/"));
        home.Should().Contain(Title).And.Contain("Tue, Jan 6 · Pay by Fri, Jan 2").And.Contain($"href=\"/CustomOrder/{First}\"");
        (await customer.GetStringAsync("/Orders")).Should().NotContain(Title, "it is already on that page").And.Contain($"/CustomOrder/{First}");
        (await other.GetStringAsync("/")).Should().NotContain(Title);
        (await app.CreateBrowser().GetStringAsync("/")).Should().NotContain(Title);
        (await owner.GetStringAsync("/Owner")).Should().NotContain(Title);

        (await CloseAsync(other, First)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await customer.GetStringAsync("/")).Should().Contain(Title, "someone else can't close it");

        (await CloseAsync(customer, First)).Location().Should().Be("/About");
        (await customer.GetStringAsync("/")).Should().NotContain(Title);
        (await customer.GetStringAsync("/Orders")).Should().Contain($"/CustomOrder/{First}", "it still has to be paid");
        (await CloseAsync(customer, First, "https://elsewhere.example")).Location().Should().Be("/");
    }

    [Test]
    public async Task OpeningItCountsAsSeenButOnlyForThem()
    {
        using var app = new StoreFactory();
        using HttpClient customer = await app.CreateCustomerBrowserAsync(Mine);
        using HttpClient owner = await app.CreateOwnerBrowserAsync();
        await ApproveAsync(app, First);

        await owner.GetAsync($"/CustomOrder/{First}");
        await app.CreateBrowser().GetAsync($"/CustomOrder/{First}");
        (await customer.GetStringAsync("/")).Should().Contain(Title);

        (await customer.GetStringAsync($"/CustomOrder/{First}")).Should().NotContain("data-approved", "that page is what the card leads to");
        (await customer.GetStringAsync("/")).Should().NotContain(Title);

        await app.WithDbAsync(db => db.CustomRequests.ExecuteUpdateAsync(s => s.SetProperty(r => r.QuoteToken, "second-link")));
        (await customer.GetStringAsync("/")).Should().Contain(Title, "a new price is news again").And.Contain("/CustomOrder/second-link");
    }

    [Test]
    public async Task ItIsGoneOnceItCannotBePaid()
    {
        using var app = new StoreFactory();
        using HttpClient customer = await app.CreateCustomerBrowserAsync(Mine);
        await ApproveAsync(app, First);
        (await customer.GetStringAsync("/")).Should().Contain(Title);

        await app.WithDbAsync(db => db.CustomRequests.ExecuteUpdateAsync(s => s.SetProperty(r => r.PaymentCutoffDate, new DateOnly(2020, 1, 1))));
        (await customer.GetStringAsync("/About")).Should().NotContain(Title, "its last day to pay has passed");

        await app.WithDbAsync(async db =>
        {
            await db.CustomRequests.ExecuteUpdateAsync(s => s.SetProperty(r => r.PaymentCutoffDate, new DateOnly(2099, 1, 2)));
            await db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid));
        });
        (await customer.GetStringAsync("/About")).Should().NotContain(Title, "it is paid");
    }

    [Test]
    public async Task TheOneToPayFirstComesBeforeOthersAndBeforeAMessage()
    {
        using var app = new StoreFactory();
        using HttpClient customer = await app.CreateCustomerBrowserAsync(Mine);
        await ApproveAsync(app, First);
        await ApproveAsync(app, "sooner", new DateOnly(2098, 12, 30), CustomRequestTypes.CustomBake);
        await app.WithDbAsync(async db =>
        {
            string userId = await db.Users.Where(u => u.Email == Mine).Select(u => u.Id).SingleAsync();
            db.Conversations.Add(new Conversation
            {
                Token = "0123456789abcdef", CustomerId = userId, Name = "Riley", Email = Mine, Topic = "Order #1", CustomerUnread = true,
                Messages = [new ConversationMessage { FromBakery = true, Body = "Hello there" }]
            });
            await db.SaveChangesAsync();
        });

        (await customer.GetStringAsync("/")).Should().Contain("Your custom bake is approved").And.NotContain(Title).And.NotContain("New message from Airbase Bakery");
        await CloseAsync(customer, "sooner");
        (await customer.GetStringAsync("/")).Should().Contain(Title).And.NotContain("New message from Airbase Bakery");
        await CloseAsync(customer, First);
        (await customer.GetStringAsync("/")).Should().Contain("New message from Airbase Bakery");
    }

    [Test]
    public async Task ARequestThatOnlySharesTheirEmailIsNotShown()
    {
        using var app = new StoreFactory();
        using HttpClient customer = await app.CreateCustomerBrowserAsync(Mine);
        await ApproveAsync(app, First, withAccount: false);
        (await customer.GetStringAsync("/")).Should().NotContain(Title);
    }
}
