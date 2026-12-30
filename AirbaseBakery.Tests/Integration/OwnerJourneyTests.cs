using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>A bake day from the owner's side: requests, prices, messages, pickups, and what happens when things go wrong.</summary>
public class OwnerJourneyTests
{
    private const string Requests = "/Owner/CustomRequests";
    private const string Orders = "/Owner/Orders";
    private const string Baker = "baker@example.com";

    [Test]
    public async Task APriceNobodyPaidTellsTheOwnerOnce()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        await SeedQuoteAsync(factory, "Gail", cutoff: new DateOnly(2020, 1, 1));
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.GetStringAsync(Requests);
        await owner.GetStringAsync(Requests);

        email.Sent.Where(m => m.To == Baker).Should().ContainSingle().Which.Subject.Should().Contain("Gail didn't pay");
        CustomRequest request = await factory.QueryDbAsync(db => db.CustomRequests.Include(r => r.Order).SingleAsync());
        request.Status.Should().Be(CustomRequestStatuses.Expired);
        request.Order!.PaymentStatus.Should().Be(PaymentStatuses.Expired);
    }

    [Test]
    public async Task FlavorRequestsForADateAreCountedAndCanBeAnsweredAndArchivedOneByOne()
    {
        using StoreFactory factory = Create(new FakeEmail());
        int roll = await factory.SeedProductAsync("Maple Roll");
        await factory.WithDbAsync(async db =>
        {
            int day = await db.PickupDays.Select(d => d.Id).SingleAsync();
            db.NextOrderRequests.AddRange(
                new NextOrderRequest { Name = "Ann", Email = "ann@example.com", Items = [new NextOrderRequestItem { ProductId = roll, Quantity = 2 }] },
                new NextOrderRequest { Name = "Ben", Email = "ben@example.com", TargetPickupDayId = day, Items = [new NextOrderRequestItem { ProductId = roll, Quantity = 3 }] });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string list = Requests + "?tab=tally";
        (await owner.GetStringAsync(list)).Should().MatchRegex(@"Maple Roll</th>\s*<td[^>]*>5<");

        string first = (await owner.PostEmptyFormAsync(list, "/Owner/Messages?handler=About&flavorsId=1")).Location()!;
        string second = (await owner.PostEmptyFormAsync(list, "/Owner/Messages?handler=About&flavorsId=1")).Location()!;
        second.Should().Be(first, "one person's request has one conversation");
        (await factory.QueryDbAsync(db => db.Conversations.SingleAsync())).Email.Should().Be("ann@example.com");

        await owner.PostEmptyFormAsync(list, Requests + "?handler=Archive&id=1");
        (await owner.GetStringAsync(list)).Should().NotContain("ann@example.com").And.Contain("ben@example.com");
    }

    [Test]
    public async Task SendingAPriceTwiceMakesOneOrderAndLongRequestsFit()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        int roll = await factory.SeedProductAsync("Maple Roll");
        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(new CustomRequest { Name = "Gail", Email = "gail@example.com", Description = new string('x', 5000) });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        for (int click = 0; click < 2; click++)
        {
            HttpResponseMessage sent = await owner.PostFormAsync(Requests, new Dictionary<string, string>
            {
                ["QuoteInput.RequestId"] = "1", ["QuoteInput.ApprovedPickupDate"] = "2099-01-01",
                ["QuoteInput.Lines[0].ProductId"] = roll.ToString(), ["QuoteInput.Lines[0].Quantity"] = "6", ["QuoteInput.Lines[0].UnitPrice"] = "5.00"
            }, Requests + "?handler=ApproveQuote");
            if (click == 0)
            {
                sent.Headers.Location!.ToString().Should().EndWith("#request-1", "the first payment link on the page may be another customer's");
            }
        }

        email.Sent.Should().ContainSingle(m => m.To == "gail@example.com");
        Order order = await factory.QueryDbAsync(db => db.Orders.SingleAsync());
        order.CustomerNotes!.Length.Should().Be(Order.MaxNotes, "SQL Server refuses anything longer");
        order.CustomerNotes.Should().EndWith("(the rest is in the request)", "it is never cut without saying so");
        CustomRequest request = await factory.QueryDbAsync(db => db.CustomRequests.SingleAsync());
        request.OrderId.Should().Be(order.Id);
        request.Status.Should().Be(CustomRequestStatuses.Quoted);
    }

    [Test]
    public async Task ABakeWithoutAPhotoCanGoOnARequest()
    {
        using StoreFactory factory = Create(new FakeEmail());
        int plain = await factory.SeedProductAsync("Plain Roll", 500, hasPhotos: false);
        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(new CustomRequest { Name = "Gail", Email = "gail@example.com", Description = "Six plain rolls" });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync(Requests + "?reviewId=1")).Should().Contain("Plain Roll — $5.00").And.NotContain("needs a photo");

        await owner.PostFormAsync(Requests, new Dictionary<string, string>
        {
            ["QuoteInput.RequestId"] = "1", ["QuoteInput.ApprovedPickupDate"] = "2099-01-01",
            ["QuoteInput.Lines[0].ProductId"] = plain.ToString(), ["QuoteInput.Lines[0].Quantity"] = "6", ["QuoteInput.Lines[0].UnitPrice"] = "5.00"
        }, Requests + "?handler=ApproveQuote");

        (await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync())).Items.Single().ProductName.Should().Be("Plain Roll");
    }

    [Test]
    public async Task ChangingAPriceDoesNotBringBackABakeThatWasLeftOut()
    {
        using StoreFactory factory = Create(new FakeEmail());
        int cinnamon = await factory.SeedProductAsync("Cinnamon");
        int lavender = await factory.SeedProductAsync("Lavender");
        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(new CustomRequest { Name = "Gail", Email = "gail@example.com", Description = "Lavender?", CatalogProductId = lavender });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync(Requests, new Dictionary<string, string>
        {
            ["QuoteInput.RequestId"] = "1", ["QuoteInput.ApprovedPickupDate"] = "2099-01-01",
            ["QuoteInput.Location"] = "Gate", ["QuoteInput.Instructions"] = "Text me",
            ["QuoteInput.Lines[0].ProductId"] = cinnamon.ToString(), ["QuoteInput.Lines[0].Quantity"] = "12", ["QuoteInput.Lines[0].UnitPrice"] = "5.00"
        }, Requests + "?handler=ApproveQuote");
        await factory.WithDbAsync(db => db.CustomRequests.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, CustomRequestStatuses.New)));

        string again = await owner.GetStringAsync(Requests + "?reviewId=1");
        again.Should().MatchRegex($"value=\"{cinnamon}\"[^>]*selected").And.NotMatchRegex($"value=\"{lavender}\"[^>]*selected");
        (await owner.GetStringAsync($"{Requests}?reviewId=1&added={lavender}")).Should().MatchRegex($"value=\"{lavender}\"[^>]*selected");
    }

    [Test]
    public async Task OnlySomethingMarkedNotABakeCanSkipTheCatalog()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        await factory.SeedProductAsync("Cinnamon");
        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(new CustomRequest { Name = "Gail", Email = "gail@example.com", Description = "Lavender rolls and candles" });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync(Requests + "?reviewId=1")).Should().MatchRegex("<details[^>]* open[^>]*>\\s*<summary[^>]*>New bake\\? Add it");

        string refused = await (await SendAsync("")).Content.ReadAsStringAsync();
        refused.Should().Contain("Add a new one to your catalog first");
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(0);

        await SendAsync("Birthday candles");
        Order order = await factory.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync());
        OrderItem candles = order.Items.Single();
        (candles.ProductId, candles.ProductName, candles.IsFee, order.TotalCents).Should().Be((null, "Birthday candles", true, 800));
        order.Bakes.Should().BeEmpty("it isn't baked, so it isn't counted or planned as a bake");
        (await factory.QueryDbAsync(db => db.Products.CountAsync())).Should().Be(1, "a one-time item stays out of the catalog");
        string token = await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.QuoteToken!).SingleAsync());
        (await factory.CreateBrowser().GetStringAsync("/CustomOrder/" + token)).Should().Contain("Birthday candles").And.MatchRegex("<span[^>]*>Pickup</span>");

        await factory.WithDbAsync(db => db.CustomRequests.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, CustomRequestStatuses.New)));
        (await owner.GetStringAsync(Requests + "?reviewId=1")).Should().Contain("value=\"Birthday candles\"", "changing the price starts from what was sent");

        Task<HttpResponseMessage> SendAsync(string what) => owner.PostFormAsync(Requests + "?reviewId=1", new Dictionary<string, string>
        {
            ["QuoteInput.RequestId"] = "1", ["QuoteInput.ApprovedPickupDate"] = "2099-01-01", ["QuoteInput.Location"] = "Gate", ["QuoteInput.Instructions"] = "Text me",
            ["QuoteInput.Lines[0].NotABake"] = what, ["QuoteInput.Lines[0].Quantity"] = "2", ["QuoteInput.Lines[0].UnitPrice"] = "4.00"
        }, Requests + "?handler=ApproveQuote");
    }

    [TestCase("TRACE")]
    [TestCase("OPTIONS")]
    [TestCase("PUT")]
    public async Task UnusedMethodsAreRefusedNotErrors(string method)
    {
        using StoreFactory factory = Create(new FakeEmail());
        HttpResponseMessage answer = await factory.CreateBrowser().SendAsync(new HttpRequestMessage(new HttpMethod(method), "/"));
        answer.StatusCode.Should().Be(System.Net.HttpStatusCode.MethodNotAllowed);
    }

    [Test]
    public async Task TheMenuSaysWhenTheSiteIsClosed()
    {
        using StoreFactory factory = Create(new FakeEmail());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/Owner")).Should().NotContain("The site is closed");

        await owner.PostFormAsync("/Owner/Settings", new Dictionary<string, string>
        {
            ["Maintenance.Enabled"] = "true", ["Maintenance.BackDate"] = "2099-01-01"
        }, "/Owner/Settings?handler=SaveMaintenance");

        (await owner.GetStringAsync("/Owner")).Should().Contain("The site is closed");
    }

    [Test]
    public async Task AMissingConfirmationIsSentOnce()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        await factory.CreateBrowser().RegisterAsync("mine@example.com");
        await factory.WithDbAsync(async db =>
        {
            Order order = Paid(await db.Users.Where(u => u.Email == "mine@example.com").Select(u => u.Id).SingleAsync(), StoreFactory.OpenPickupDate);
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.PostEmptyFormAsync(Orders, Orders + "?handler=Tell&id=1");
        await owner.PostEmptyFormAsync(Orders, Orders + "?handler=Tell&id=1");

        email.Sent.Should().ContainSingle().Which.Subject.Should().Contain("confirmed");
    }

    [Test]
    public async Task ADayThatHasPassedIsClosedInOneClickWithoutEmailingAnyone()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        await factory.WithDbAsync(async db =>
        {
            db.Orders.AddRange(Paid("a", new DateOnly(2020, 1, 1)), Paid("b", new DateOnly(2020, 1, 1)));
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string late = Text(await owner.GetStringAsync(Orders + "?tab=late"));
        late.Should().Contain("Everyone picked up");

        await owner.PostEmptyFormAsync(Orders + "?tab=late", Orders + "?handler=DayCollected&day=2020-01-01&tab=late");

        (await factory.QueryDbAsync(db => db.Orders.CountAsync(o => o.FulfillmentStatus == FulfillmentStatuses.Collected))).Should().Be(2);
        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task UndoingAPickupPutsTheOrderBackOnTheListToMake()
    {
        using StoreFactory factory = Create(new FakeEmail());
        await factory.WithDbAsync(async db =>
        {
            Order order = Paid("a", StoreFactory.OpenPickupDate);
            order.FulfillmentStatus = FulfillmentStatuses.Collected;
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        Text(await owner.GetStringAsync(Orders + "?tab=all")).Should()
            .Contain("id=1&status=Pending");
    }

    [Test]
    public async Task NoReplyNeededDoesNotHideAMessageTheOwnerHasNotSeen()
    {
        using StoreFactory factory = Create(new FakeEmail());
        await AskAsync(factory.CreateBrowser(), "Any nuts?");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.PostFormAsync("/Owner/Messages/1", new Dictionary<string, string> { ["seen"] = "0" }, "/Owner/Messages/1?handler=Done");
        (await WaitingAsync(factory)).Should().BeTrue();

        await owner.PostFormAsync("/Owner/Messages/1", new Dictionary<string, string> { ["seen"] = "1" }, "/Owner/Messages/1?handler=Done");
        (await WaitingAsync(factory)).Should().BeFalse();
    }

    [Test]
    public async Task ClickingSendTwiceSendsOneMessage()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        await AskAsync(factory.CreateBrowser(), "Any nuts?");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        for (int click = 0; click < 2; click++)
        {
            await owner.PostFormAsync("/Owner/Messages/1", new Dictionary<string, string> { ["Body"] = "None at all." });
        }

        email.Sent.Should().ContainSingle(m => m.To == "jamie@example.com");
        (await factory.QueryDbAsync(db => db.ConversationMessages.CountAsync())).Should().Be(2);
    }

    [Test]
    public async Task CustomersCannotUseTheOwnersInbox()
    {
        using StoreFactory factory = Create(new FakeEmail());
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("mine@example.com");
        await AskAsync(customer, "Hello?");

        (await customer.GetAsync("/Owner/Messages/1")).Location().Should().Contain("AccessDenied");
        (await customer.PostEmptyFormAsync("/Contact", "/Owner/Messages/1?handler=Delete")).Location().Should().Contain("AccessDenied");
        (await factory.QueryDbAsync(db => db.Conversations.CountAsync())).Should().Be(1);
    }

    [Test]
    public async Task AFloodOfRequestsEmailsTheOwnerOnceAndStrangersNever()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.AddRange(Enumerable.Range(1, 25).Select(n => new CustomRequest { Name = "Bot", Email = $"bot{n}@example.com", Description = "x" }));
            await db.SaveChangesAsync();
        });
        HttpClient guest = await factory.CreateCustomerBrowserAsync();
        for (int n = 0; n < 3; n++)
        {
            await RequestAsync(guest, "Gail", $"stranger{n}@example.com");
        }

        email.Sent.Select(m => m.To).Should().Equal(Baker);
        email.Sent.Single().Subject.Should().Contain("Lots of requests");
    }

    [Test]
    public async Task AFloodOfMessagesEmailsTheOwnerOnce()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        await factory.WithDbAsync(async db =>
        {
            db.Conversations.AddRange(Enumerable.Range(1, 25).Select(n => new Conversation { Token = $"token{n}", Name = "Bot", Topic = "x", NeedsReply = true }));
            await db.SaveChangesAsync();
        });
        HttpClient guest = factory.CreateBrowser();
        for (int n = 0; n < 3; n++)
        {
            await AskAsync(guest, $"Question {n}");
        }

        email.Sent.Should().ContainSingle().Which.Subject.Should().Contain("Lots of messages");
    }

    [Test]
    public async Task TheReceiptForARequestDoesNotRepeatTheTypedName()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        await RequestAsync(await factory.CreateCustomerBrowserAsync(), "Win big at evil.example", "stranger@example.com");

        var receipt = email.Sent.Should().ContainSingle(m => m.To == "stranger@example.com").Subject;
        (receipt.Subject + receipt.PlainText + receipt.Html).Should().NotContain("evil.example");
    }

    [Test]
    public async Task CallingOffADayCancelsUnpaidCustomOrdersAndNamesAnyBeingPaid()
    {
        var email = new FakeEmail();
        var stripe = FakeStripe.Accepting();
        using StoreFactory factory = Create(email, stripe);
        await SeedQuoteAsync(factory, "Ann", intent: "pi_ann");
        await SeedQuoteAsync(factory, "Ben", intent: "pi_ben");
        stripe.Intents["pi_ann"] = new FakeStripe.Intent { Id = "pi_ann", Amount = 800, OrderId = "1" };
        stripe.Intents["pi_ben"] = new FakeStripe.Intent { Id = "pi_ben", Amount = 800, OrderId = "2", Status = "processing" };
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string confirm = "/Owner/PickupDates?callOff=2099-01-01";
        Text(await owner.GetStringAsync(confirm)).Should().Contain("2 requests nobody has paid for yet");

        await owner.PostFormAsync(confirm, new Dictionary<string, string> { ["date"] = "2099-01-01", ["reason"] = "I'm sick, sorry!" },
            "/Owner/PickupDates?handler=CallOff");

        stripe.Intents["pi_ann"].Status.Should().Be("canceled");
        email.Sent.Should().ContainSingle().Which.To.Should().Be("ann@example.com");
        email.Sent[0].PlainText.Should().Contain("I'm sick, sorry!");
        (await factory.QueryDbAsync(db => db.CustomRequests.OrderBy(r => r.Id).Select(r => r.Status).ToListAsync()))
            .Should().Equal(CustomRequestStatuses.Declined, CustomRequestStatuses.Quoted);
        (await factory.QueryDbAsync(db => db.Orders.OrderBy(o => o.Id).Select(o => o.PaymentStatus).ToListAsync()))
            .Should().Equal(PaymentStatuses.Expired, PaymentStatuses.Pending);
        Text(await owner.GetStringAsync("/Owner/PickupDates")).Should().Contain("Ben's request is being paid for right now");
    }

    private static StoreFactory Create(FakeEmail email, FakeStripe? stripe = null)
    {
        Dictionary<string, string?> settings = stripe is null ? [] : FakeStripe.Settings();
        settings["Email:Owner"] = Baker;
        return new StoreFactory(settings, stripeHandler: stripe, emailDelivery: email);
    }

    private static Order Paid(string customerId, DateOnly pickup) => new()
    {
        CustomerId = customerId, PaymentStatus = PaymentStatuses.Paid, PickupDate = pickup, CreatedAt = DateTimeOffset.UtcNow,
        Items = [new OrderItem { ProductName = "Classic Roll", Quantity = 2, UnitPriceCents = 400 }]
    };

    private static Task SeedQuoteAsync(StoreFactory factory, string name, DateOnly? cutoff = null, string? intent = null) =>
        factory.WithDbAsync(async db =>
        {
            string address = $"{name.ToLowerInvariant()}@example.com";
            var request = new CustomRequest
            {
                Name = name, Email = address, Description = "Rolls", Status = CustomRequestStatuses.Quoted,
                QuoteToken = "quote-" + name, PaymentCutoffDate = cutoff
            };
            db.CustomRequests.Add(request);
            await db.SaveChangesAsync();
            Order order = Paid("guest:" + address, StoreFactory.OpenPickupDate);
            order.PaymentStatus = PaymentStatuses.Pending;
            order.IsCustomOrder = true;
            order.CustomRequestId = request.Id;
            order.StripePaymentIntentId = intent;
            request.Order = order;
            await db.SaveChangesAsync();
        });

    private static Task<HttpResponseMessage> AskAsync(HttpClient client, string message) =>
        client.PostFormAsync("/Contact", new Dictionary<string, string>
        {
            ["Input.Name"] = "Jamie", ["Input.Email"] = "jamie@example.com", ["Input.Topic"] = "General question", ["Input.Message"] = message
        }, "/Contact?handler=SendMessage");

    private static Task<HttpResponseMessage> RequestAsync(HttpClient client, string name, string address) =>
        client.PostFormAsync("/CustomRequest", new Dictionary<string, string>
        {
            ["Input.RequestType"] = CustomRequestTypes.CatalogRequest, ["Input.Name"] = name, ["Input.Email"] = address,
            ["Input.Description"] = "Lavender rolls please"
        });

    private static Task<bool> WaitingAsync(StoreFactory factory) =>
        factory.QueryDbAsync(db => db.Conversations.Select(c => c.NeedsReply).SingleAsync());

    private static string Text(string html) => WebUtility.HtmlDecode(html);
}
