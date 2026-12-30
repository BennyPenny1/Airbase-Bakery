using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Rules that several pages and emails follow, so they have to give the same answer everywhere.</summary>
[Category("Integration")]
public class OneRuleTests
{
    private static readonly DateOnly Day = StoreFactory.OpenPickupDate;
    private FakeEmail email = null!;
    private StoreFactory factory = null!;
    private int roll, dayId;

    [SetUp]
    public async Task SetUp()
    {
        email = new FakeEmail();
        factory = new StoreFactory(new Dictionary<string, string?> { ["Email:Owner"] = "baker@example.com", ["Stripe:PublicOrigin"] = "https://shop.example" }, emailDelivery: email);
        roll = await factory.SeedProductAsync();
        dayId = await factory.QueryDbAsync(db => db.PickupDays.Select(d => d.Id).SingleAsync());
    }

    [TearDown]
    public void TearDown() => factory.Dispose();

    private async Task<T> UseAsync<TService, T>(Func<TService, Task<T>> work) where TService : notnull
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private Task SettingsAsync(Action<StoreSettings> change) => factory.WithDbAsync(async db =>
    {
        change(await db.SettingsForEditAsync());
        await db.SaveChangesAsync();
    });

    private Task ShutAsync(string how) => how switch
    {
        "sign" => SettingsAsync(s => s.MaintenanceEnabled = true),
        "pause" => SettingsAsync(s => s.OrdersPaused = true),
        _ => factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.IsPublished, false)))
    };

    private Task SubscribeAsync() => factory.WithDbAsync(async db =>
    {
        db.PickupSubscribers.Add(new PickupSubscriber { Email = "p1@example.com", UnsubscribeToken = "t1" });
        await db.SaveChangesAsync();
    });

    /// <summary>Kim's orders for the day, all handed over at once.</summary>
    private async Task<string> KimOrdersAsync(int orders, string progress = FulfillmentStatuses.Pending)
    {
        await factory.CreateBrowser().RegisterAsync("kim@example.com");
        string kim = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "kim@example.com").Select(u => u.Id).SingleAsync());
        await factory.WithDbAsync(async db =>
        {
            db.Orders.AddRange(Enumerable.Range(0, orders).Select(_ => new Order
            {
                CustomerId = kim, PickupDate = Day, PaymentStatus = PaymentStatuses.Paid, FulfillmentStatus = progress, CreatedAt = DateTimeOffset.UtcNow,
                Items = [new OrderItem { ProductId = roll, ProductName = "Classic roll", Quantity = 2, UnitPriceCents = 425 }]
            }));
            await db.SaveChangesAsync();
        });
        email.Sent.Clear();
        return kim;
    }

    [TestCase("sign", "the closed sign is up")]
    [TestCase("pause", "orders are paused")]
    [TestCase("hidden", "nobody can order for Thursday, January 1")]
    public async Task NobodyIsEmailedAboutADateTheyCannotOrderFor(string how, string why)
    {
        await SubscribeAsync();
        await factory.WithDbAsync(async db =>
        {
            db.EmailCampaigns.Add(new EmailCampaign
            {
                Subject = "Earlier", MessageBody = "Open", PickupDayId = dayId, Audience = CampaignAudiences.Subscribers,
                Status = CampaignStatuses.Failed, RecipientCount = 1, CreatedAt = DateTimeOffset.UtcNow.AddHours(-1)
            });
            await db.SaveChangesAsync();
        });
        await ShutAsync(how);
        int unfinished = await factory.QueryDbAsync(db => db.EmailCampaigns.Select(c => c.Id).SingleAsync());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        email.Sent.Clear();

        using HttpResponseMessage answer = await owner.PostFormAsync("/Owner/Emails", new Dictionary<string, string>
        {
            ["Compose.Words.Subject"] = "Open!", ["Compose.Words.Body"] = "Orders are open.", ["Compose.Audience"] = CampaignAudiences.Subscribers, ["Compose.PickupDayId"] = dayId.ToString()
        }, "/Owner/Emails?handler=SendCampaign");
        CampaignSendResult? rest = await UseAsync<PickupBroadcastService, CampaignSendResult?>(b => b.SendRestAsync(unfinished, "https://x"));

        (await answer.Content.ReadAsStringAsync()).Should().Contain(why);
        rest.Should().BeNull();
        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task AnUnfinishedPromoEmailWaitsWhileNobodyCanOrder()
    {
        await SubscribeAsync();
        await factory.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(new PromoCode { Code = "TEN", PercentOff = 10, EmailSubject = "Hi", EmailBody = "Ten off", EmailsUnsent = 1 });
            await db.SaveChangesAsync();
        });
        int id = await factory.QueryDbAsync(db => db.PromoCodes.Select(p => p.Id).SingleAsync());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        email.Sent.Clear();

        await ShutAsync("sign");
        await owner.PostEmptyFormAsync("/Owner/Promos", $"/Owner/Promos?handler=SendRest&id={id}");
        email.Sent.Should().BeEmpty();
        await SettingsAsync(s => s.MaintenanceEnabled = false);
        await owner.PostEmptyFormAsync("/Owner/Promos", $"/Owner/Promos?handler=SendRest&id={id}");

        email.Sent.Should().Contain(m => m.To == "p1@example.com");
    }

    [Test]
    public async Task WhatACustomerAddedLaterCountsOnceAndGetsOneEmail()
    {
        string kim = await KimOrdersAsync(2);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync($"/Owner/PickupDateWizard?id={dayId}")).Should().Contain("email the 1 customer ");
        (await owner.GetStringAsync("/Owner/Calendar?handler=Events&start=2099-01-01T00:00:00Z&end=2099-01-31T00:00:00Z")).Should().Contain("\"1 order\"");
        (await UpcomingAsync(kim)).Should().Be(1);
        (await UseAsync<OrderNotifications, (int, int)>(n => n.SendPickupChangedAsync(Day))).Should().Be((1, 1));
        email.Sent.Should().ContainSingle(m => m.To == "kim@example.com");
    }

    [Test]
    public async Task WhatWasPickedUpIsNoLongerWaiting()
    {
        string kim = await KimOrdersAsync(1, FulfillmentStatuses.Collected);

        (await UpcomingAsync(kim)).Should().Be(0);
        await UseAsync<OrderNotifications, bool>(async n =>
        {
            await n.RetryUnsentConfirmationsAsync(Day, "https://x");
            return true;
        });

        email.Sent.Should().BeEmpty("they have it already, so it needs no confirmation");
    }

    /// <summary>An email that reached one of two people: sending it again says so, a corrected one goes out, and nobody hears of a date that's gone.</summary>
    [Test]
    public async Task AnUnfinishedAnnouncementIsNeverCalledDone()
    {
        await SubscribeAsync();
        await factory.WithDbAsync(async db => { db.PickupSubscribers.Add(new PickupSubscriber { Email = "p2@example.com", UnsubscribeToken = "t2" }); await db.SaveChangesAsync(); });
        email.Refuse.Add("p2@example.com");
        var draft = new EmailDraft("Open!", "Open!", "Come by.", dayId);
        Task<CampaignSendResult> SendAsync(EmailDraft which) => UseAsync<PickupBroadcastService, CampaignSendResult>(s => s.SendCampaignAsync(which, "https://shop.example"));
        await SendAsync(draft);

        CampaignSendResult again = await SendAsync(draft);
        (again.AlreadySent, again.IsDone).Should().Be((true, false));
        again.InWords.Should().Contain("reached 1 of 2");
        (await SendAsync(draft with { Headline = "Fixed" })).AlreadySent.Should().BeFalse();

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync("/Owner/PickupDates", new() { ["id"] = $"{dayId}" }, $"/Owner/PickupDates?handler=Delete&id={dayId}");
        email.Refuse.Clear();
        email.Sent.Clear();
        foreach (int campaign in await factory.QueryDbAsync(db => db.EmailCampaigns.Select(c => c.Id).ToListAsync()))
        {
            (await UseAsync<PickupBroadcastService, CampaignSendResult?>(s => s.SendRestAsync(campaign, "https://shop.example"))).Should().BeNull();
        }

        email.Sent.Should().BeEmpty("the date is gone");
    }

    [Test]
    public async Task SomeoneWhoAsksTwiceIsOnePerson()
    {
        await factory.WithDbAsync(async db =>
        {
            foreach (string address in new[] { "jane@example.com", "Jane@Example.com", "sam@example.com" })
            {
                db.NextOrderRequests.Add(new NextOrderRequest { Name = "J", Email = address, CreatedAt = DateTimeOffset.UtcNow, Items = [new() { ProductId = roll, Quantity = 2 }] });
            }

            await db.SaveChangesAsync();
        });

        BakeRequests requests = await factory.QueryDbAsync(db => BakeRequests.ForNextDateAsync(db));

        requests.People.Should().Be(2);
        requests.Wanted.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Quantity = 6, People = 2 });
        (await (await factory.CreateOwnerBrowserAsync()).GetStringAsync("/Owner/PickupDates")).Should().Contain("2 customers are waiting");
    }

    [TestCase(CustomRequestStatuses.Declined, null)]
    [TestCase(CustomRequestStatuses.Expired, "Enjoy!")]
    public async Task OnlyAFriendlyMessageComesBackWithANewPrice(string status, string? kept)
    {
        CustomRequest request = await QuoteAsync();
        await factory.WithDbAsync(db => db.CustomRequests.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, status).SetProperty(r => r.OwnerResponse, "Enjoy!")));

        await UseAsync<CustomRequestExpiry, int>(async quotes => { await quotes.StartOverAsync(request.Id); return 0; });

        (await factory.QueryDbAsync(db => db.CustomRequests.AsNoTracking().SingleAsync())).Should().BeEquivalentTo(new { Status = CustomRequestStatuses.New, OwnerResponse = kept });
    }

    /// <summary>A guest's order joined an account that already had one for the date. The emailed link still works where they aren't signed in.</summary>
    [Test]
    public async Task AGuestsLinkKeepsWorkingNextToAnAccountsOrder()
    {
        await factory.WithDbAsync(async db =>
        {
            foreach (string? key in new[] { null, "secretkey" })
            {
                db.Orders.Add(new Order
                {
                    CustomerId = "account", GuestKey = key, PickupDate = Day, PaymentStatus = PaymentStatuses.Paid, CreatedAt = DateTimeOffset.UtcNow,
                    Items = [new OrderItem { ProductName = "Roll", ProductId = roll, Quantity = 1, UnitPriceCents = 500 }]
                });
                await db.SaveChangesAsync();
            }
        });
        int id = await factory.QueryDbAsync(db => db.Orders.Where(o => o.GuestKey != null).Select(o => o.Id).SingleAsync());
        HttpClient phone = factory.CreateBrowser();

        string page = System.Net.WebUtility.HtmlDecode(await phone.GetStringAsync(Order.PassPath(id, "secretkey")));

        string calendar = System.Text.RegularExpressions.Regex.Match(page, "href=\"([^\"]*handler=Calendar[^\"]*)\"").Groups[1].Value;
        ((int)(await phone.GetAsync(calendar)).StatusCode).Should().BeLessThan(400, calendar);
        (await phone.PostFormAsync(Order.PassPath(id, "secretkey"), new(), Order.PassPath(id, "secretkey") + "&handler=Ask")).Location().Should().StartWith("/Messages/");
    }

    [Test]
    public void OnePersonsNotesStayTogetherHoweverTheyTypeTheirEmail()
    {
        Order With(int id, string notes) => new() { Id = id, CustomerNotes = notes, Items = [new OrderItem { ProductId = 1, ProductName = "Roll", Quantity = 1 }] };

        BakeNotes.Of([With(1, "Extra icing"), With(2, "extra icing"), With(3, "Extra icing")],
                new Dictionary<int, OrderCustomer> { [1] = new("Gus", "g@x.com"), [2] = new("Gus Lee", "G@X.com ") }, _ => true)
            .Select(c => (c.Customer, c.Quantity)).Should().Equal(("Account unavailable", 1), ("Gus", 2));
    }

    [Test]
    public async Task TheNextBakeIsFoundBehindHiddenDates()
    {
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.RemoveRange(db.PickupDays);
            for (int i = 0; i < 5; i++)
            {
                db.PickupDays.Add(new PickupDay { Date = Day.AddDays(7 * i), IsPublished = i == 4, Title = i == 4 ? "The open one" : null, Items = [new PickupDayItem { ProductId = roll }] });
            }

            await db.SaveChangesAsync();
        });

        (await (await factory.CreateOwnerBrowserAsync()).GetStringAsync("/Owner")).Should().Contain(Format.ShortDate(Day.AddDays(28)));
    }

    private Task<int> UpcomingAsync(string userId) => UseAsync<AccountData, int>(a => a.UpcomingOrdersAsync(new IdentityUser { Id = userId }));

    private Task<CustomRequest> QuoteAsync() => factory.QueryDbAsync(async db =>
    {
        var order = new Order
        {
            CustomerId = "guest:1", IsCustomOrder = true, PickupDate = Day, PaymentStatus = PaymentStatuses.Pending, CreatedAt = DateTimeOffset.UtcNow,
            Items = [new OrderItem { ProductName = "Cake", Quantity = 1, UnitPriceCents = 5000 }]
        };
        var request = new CustomRequest
        {
            Name = "Sam", Email = "sam@example.com", Description = "Cake", RequestType = CustomRequestTypes.CustomBake, Status = CustomRequestStatuses.Quoted,
            QuoteToken = "tok", Order = order, CreatedAt = DateTimeOffset.UtcNow
        };
        db.CustomRequests.Add(request);
        await db.SaveChangesAsync();
        order.CustomRequestId = request.Id;
        await db.SaveChangesAsync();
        return await db.CustomRequests.AsNoTracking().Include(r => r.Order).SingleAsync();
    });

    [TestCase(CustomRequestStatuses.RejectedByCustomer)]
    [TestCase(CustomRequestStatuses.Expired)]
    public async Task APaymentThatLandsWhileAPriceIsClosedWins(string status)
    {
        CustomRequest loadedBefore = await QuoteAsync();
        await factory.WithDbAsync(db => db.Orders.ExecuteUpdateAsync(s => s.SetProperty(o => o.PaymentStatus, PaymentStatuses.Paid)));

        (await UseAsync<CustomRequestExpiry, bool>(q => q.CancelUnpaidAsync(loadedBefore, status))).Should().BeFalse();

        CustomRequest now = await factory.QueryDbAsync(db => db.CustomRequests.Include(r => r.Order).SingleAsync());
        (now.Status, now.Order!.PaymentStatus).Should().Be((CustomRequestStatuses.Paid, PaymentStatuses.Paid));
    }

    [Test]
    public async Task ADateWithAnUnpaidPriceSaysWhatToDo()
    {
        await QuoteAsync();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync("/Owner/PickupDates", new() { ["id"] = $"{dayId}" }, $"/Owner/PickupDates?handler=Delete&id={dayId}");

        (await factory.QueryDbAsync(db => db.PickupDays.CountAsync())).Should().Be(1);
        (await owner.GetStringAsync("/Owner/PickupDates")).Should().Contain("is waiting for payment. Delete it in Requests and make a new one, or call the day off.");
    }

    [Test]
    public async Task APriceCanBeDeclinedAndThenSetAgain()
    {
        CustomRequest request = await QuoteAsync();
        await factory.CreateBrowser().PostEmptyFormAsync("/CustomOrder/tok", "/CustomOrder/tok?handler=DeclineQuote");
        CustomRequest declined = await factory.QueryDbAsync(db => db.CustomRequests.Include(r => r.Order).SingleAsync());
        (declined.Status, declined.Order!.PaymentStatus).Should().Be((CustomRequestStatuses.RejectedByCustomer, PaymentStatuses.Expired));
        declined.CustomerRespondedAt.Should().NotBeNull();

        await (await factory.CreateOwnerBrowserAsync()).PostEmptyFormAsync("/Owner/CustomRequests", $"/Owner/CustomRequests?handler=ChangePrice&requestId={request.Id}");

        CustomRequest again = await factory.QueryDbAsync(db => db.CustomRequests.SingleAsync());
        (again.Status, again.OrderId, again.QuoteToken, again.HandledAt).Should().Be((CustomRequestStatuses.New, null, null, null));
    }

    /// <summary>What she sees while writing is what arrives, on both pages that announce a date.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TheEmailPreviewShowsWhatTheEmailWillSay(bool newDate)
    {
        await SubscribeAsync();
        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.PickupWindow, "9:00 AM – 11:00 AM").SetProperty(d => d.OrderCutoffDate, Day.AddDays(-2))));
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage answer = newDate
            ? await owner.PostFormAsync("/Owner/PickupDateWizard", new Dictionary<string, string>
            {
                // The last day to order is left empty, so the site picks it. And a sale price nobody means.
                ["Input.Date"] = "2099-01-08", ["Input.StartTime"] = "09:00", ["Input.EndTime"] = "11:00", ["Input.Products[0].OnSale"] = "true", ["Input.Products[0].SalePrice"] = "99999999999",
                ["Input.Location"] = "Front gate", ["Input.Instructions"] = "Look for the blue car.", ["Input.Words.Subject"] = "Open!", ["Input.Words.Body"] = "Come by.",
                ["Input.EmailIncludeMenu"] = "true", ["Input.EmailIncludePickupInfo"] = "true",
                ["Input.Products[0].ProductId"] = roll.ToString(), ["Input.Products[0].Selected"] = "true", ["Input.Products[0].StockLimit"] = "24", ["Input.Products[0].MaxPerOrder"] = "6"
            }, "/Owner/PickupDateWizard?handler=Preview")
            : await owner.PostFormAsync("/Owner/Emails", new Dictionary<string, string>
            {
                ["Compose.Words.Subject"] = "Open!", ["Compose.Words.Body"] = "Come by.", ["Compose.Audience"] = CampaignAudiences.Subscribers, ["Compose.PickupDayId"] = dayId.ToString(),
                ["Compose.IncludeMenu"] = "true", ["Compose.IncludePickupInfo"] = "true"
            }, "/Owner/Emails?handler=Preview");

        string html = System.Net.WebUtility.HtmlDecode(System.Text.Json.JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.GetProperty("html").GetString()!);
        html.Should().Contain("Come by.").And.Contain("Front gate").And.Contain("Order by").And.Contain("Classic roll").And.Contain("you signed up for news and offers")
            .And.NotContain("per customer").And.NotContain("Look for the blue car.", "finding the place comes with an order");
        html.Contains("24 available").Should().Be(newDate, "a bake without a limit says nothing about one");
        (await factory.QueryDbAsync(db => db.PickupDays.CountAsync())).Should().Be(1, "looking saves nothing");
    }

    [Test]
    public async Task ThePriceEmailSaysWhereToPickItUp()
    {
        CustomRequest request = await QuoteAsync();

        await UseAsync<OrderNotifications, bool>(n => n.SendCustomQuoteToCustomerAsync(request.Id, "https://x"));

        string text = email.Sent.Single(m => m.To == "sam@example.com").PlainText;
        text.Should().Contain("Front gate").And.Contain("Look for the blue car.");
    }

    [Test]
    public async Task TheFinalCountLinksToWhatToMake()
    {
        await KimOrdersAsync(1);
        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.OrdersClosedManually, true)));

        await new StoreTimer(factory.Services.GetRequiredService<IServiceScopeFactory>(), factory.Services.GetRequiredService<ILogger<StoreTimer>>()).CheckClosedWindowsAsync();

        email.Sent.Single(m => m.Subject.StartsWith("Orders closed")).PlainText.Should().Contain($"https://shop.example/Owner/Planner?pickupDayId={dayId}");
    }

    [Test]
    public async Task TheCartSaysSoldNearlyOutWhenTheMenuDoes()
    {
        await factory.WithDbAsync(async db =>
        {
            await db.PickupDayItems.ExecuteUpdateAsync(s => s.SetProperty(i => i.StockLimit, 100));
            db.Orders.Add(new Order
            {
                CustomerId = "someone", PickupDate = Day, PaymentStatus = PaymentStatuses.Paid, CreatedAt = DateTimeOffset.UtcNow,
                Items = [new OrderItem { ProductId = roll, ProductName = "Classic roll", Quantity = 80, UnitPriceCents = 425 }]
            });
            await db.SaveChangesAsync();
        });
        HttpClient customer = factory.CreateBrowser();
        await customer.AddToCartAsync(roll, 2);

        (await customer.GetStringAsync("/Cart")).Should().Contain("Only 20 left");
    }
}
