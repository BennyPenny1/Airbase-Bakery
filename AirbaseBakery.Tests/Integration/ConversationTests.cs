using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Messages between a customer and the bakery, and who is told that someone is waiting.</summary>
public class ConversationTests
{
    private static readonly Dictionary<string, string?> OwnerEmail = new() { ["Email:Owner"] = "baker@example.com" };

    [Test]
    public async Task AGuestAndTheOwnerCanTalkAndEachIsToldWhenItsTheirTurn()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(OwnerEmail, emailDelivery: email);
        HttpClient guest = factory.CreateBrowser();
        string thread = await AskAsync(guest, "Any nuts?");
        email.Sent.Should().ContainSingle().Which.To.Should().Be("baker@example.com");

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Text(await owner.GetStringAsync("/Owner")).Should().Contain("waiting for a reply");
        int id = await factory.QueryDbAsync(db => db.Conversations.Select(c => c.Id).SingleAsync());
        await SayAsync(owner, $"/Owner/Messages/{id}", "No nuts at all.");

        email.Sent.Should().HaveCount(2);
        email.Sent[1].To.Should().Be("jamie@example.com");
        email.Sent[1].PlainText.Should().Contain("No nuts at all.").And.Contain(thread);
        Text(await owner.GetStringAsync("/Owner")).Should().NotContain("waiting for a reply");
        Text(await guest.GetStringAsync(thread)).Should().Contain("No nuts at all.");
        (await factory.QueryDbAsync(db => db.Conversations.SingleAsync())).CustomerUnread.Should().BeFalse("the guest opened it");
    }

    [Test]
    public async Task SeveralMessagesInARowEmailTheOwnerOnlyOnce()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(OwnerEmail, emailDelivery: email);
        HttpClient guest = factory.CreateBrowser();
        string thread = await AskAsync(guest, "One");
        await SayAsync(guest, thread, "Two");
        await SayAsync(guest, thread, "Three");

        email.Sent.Should().ContainSingle();
        (await factory.QueryDbAsync(db => db.ConversationMessages.CountAsync())).Should().Be(3);
    }

    [Test]
    public async Task AskingAboutAnOrderAlwaysOpensTheSameConversationAndOnlyForItsOwner()
    {
        using var factory = new StoreFactory();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("mine@example.com");
        int orderId = await PaidOrderAsync(factory, "mine@example.com");
        string first = (await AboutAsync(customer, "/Orders", $"/Messages?handler=About&orderId={orderId}")).Location()!;
        string second = (await AboutAsync(customer, "/Orders", $"/Messages?handler=About&orderId={orderId}")).Location()!;
        second.Should().Be(first);

        HttpClient stranger = factory.CreateBrowser();
        await stranger.RegisterAsync("other@example.com");
        (await AboutAsync(stranger, "/Orders", $"/Messages?handler=About&orderId={orderId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stranger.GetAsync("/Messages/0123456789abcdef")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await AboutAsync(owner, "/Owner/Orders", $"/Owner/Messages?handler=About&orderId={orderId}");
        (await factory.QueryDbAsync(db => db.Conversations.CountAsync())).Should().Be(1);
    }

    [Test]
    public async Task ACustomerSeesThatAReplyIsWaitingUntilTheyReadIt()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("mine@example.com");
        int orderId = await PaidOrderAsync(factory, "mine@example.com");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string inbox = (await AboutAsync(owner, "/Owner/Orders", $"/Owner/Messages?handler=About&orderId={orderId}")).Location()!;
        await SayAsync(owner, inbox, "Could you come at 10?");

        (await customer.GetStringAsync("/")).Should().Contain("1<span class=\"visually-hidden\"> new message</span>").And.Contain("New message from Airbase Bakery").And.Contain("Could you come at 10?").And.NotContain("@if");
        (await owner.GetStringAsync("/Owner")).Should().NotContain("New message from Airbase Bakery");
        (await customer.GetStringAsync("/Messages")).Should().NotContain("New message from Airbase Bakery", "the list already shows it")
            .And.Contain("pipeline-tab-count", "the Messages tab has the number");
        (await customer.GetStringAsync("/Orders")).Should().Contain("pipeline-tab-count", "so do the other tabs under Account");
        string token = await factory.QueryDbAsync(db => db.Conversations.Select(c => c.Token).SingleAsync());
        (await owner.GetAsync("/Messages/" + token)).Location().Should().Be(inbox, "the owner looking must not count as read");
        Text(await customer.GetStringAsync("/Messages/" + token)).Should().Contain("Could you come at 10?");
        (await customer.GetStringAsync("/")).Should().NotContain(" new message</span>");
    }

    [Test]
    public async Task AQuestionFromBeforeTheyHadAnAccountMovesIntoItFromItsLink()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        HttpClient browser = factory.CreateBrowser();
        string thread = await AskAsync(browser, "Any nuts?");

        HttpClient stranger = factory.CreateBrowser();
        await stranger.RegisterAsync("other@example.com");
        await stranger.GetStringAsync(thread);
        (await stranger.GetStringAsync("/Messages")).Should().Contain("No messages yet", "it isn't their address");

        await browser.RegisterAsync("jamie@example.com");
        (await browser.GetStringAsync("/Messages")).Should().Contain("No messages yet", "an address alone doesn't prove it's theirs");
        await browser.GetStringAsync(thread);
        (await browser.GetStringAsync("/Messages")).Should().Contain("Any nuts?");
    }

    [Test]
    public async Task AFailedEmailIsReportedToTheOwner()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail { Fail = true });
        await AskAsync(factory.CreateBrowser(), "Hello?");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await SayAsync(owner, "/Owner/Messages/1", "Hi!");
        Text(await owner.GetStringAsync("/Owner/Messages/1")).Should().Contain("the email didn't go out");
    }

    private static async Task<string> AskAsync(HttpClient client, string message)
    {
        using HttpResponseMessage sent = await client.PostFormAsync("/Contact", new Dictionary<string, string>
        {
            ["Input.Name"] = "Jamie", ["Input.Email"] = "jamie@example.com", ["Input.Topic"] = "General question", ["Input.Message"] = message
        }, "/Contact?handler=SendMessage");
        return sent.Location()!;
    }

    private static async Task SayAsync(HttpClient client, string page, string message)
    {
        using HttpResponseMessage sent = await client.PostFormAsync(page, new Dictionary<string, string> { ["Body"] = message }, page);
        sent.StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    private static Task<HttpResponseMessage> AboutAsync(HttpClient client, string from, string action) =>
        client.PostEmptyFormAsync(from, action);

    private static async Task<int> PaidOrderAsync(StoreFactory factory, string email)
    {
        int id = 0;
        await factory.WithDbAsync(async db =>
        {
            var order = new Order
            {
                CustomerId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(),
                PaymentStatus = PaymentStatuses.Paid, PickupDate = StoreFactory.OpenPickupDate,
                Items = [new OrderItem { ProductName = "Classic Roll", Quantity = 2, UnitPriceCents = 400 }]
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            id = order.Id;
        });
        return id;
    }

    private static string Text(string html) => WebUtility.HtmlDecode(html);
}
