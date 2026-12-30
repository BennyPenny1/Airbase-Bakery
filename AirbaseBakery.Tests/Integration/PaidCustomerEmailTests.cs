using System.Net;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Owner")]
public class PaidCustomerEmailTests
{
    private const string Studio = "/Owner/Emails";
    private static readonly DateOnly Day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5);

    [Test]
    public async Task OnlyPeopleWithAPaidOrderForThatDateAreEmailedOnce()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        int dayId = await SeedDayAsync(factory, Day);
        await factory.WithDbAsync(async db =>
        {
            db.Users.AddRange(
                User("paid", "paid@example.com"), User("pending", "pending@example.com"),
                User("refunding", "refunding@example.com"), User("refunded", "refunded@example.com"),
                User("other", "other@example.com"));
            db.PickupSubscribers.Add(new PickupSubscriber { Email = "fan@example.com", UnsubscribeToken = "t", IsSubscribed = true });
            var guest = new CustomRequest { Name = "Guest", Email = "guest@example.com", Description = "Tray", QuoteToken = "guest-token" };
            var sameAddress = new CustomRequest { Name = "Paid", Email = "PAID@example.com", Description = "Tray" };
            db.CustomRequests.AddRange(guest, sameAddress);
            await db.SaveChangesAsync();
            db.Orders.AddRange(
                Order("paid"), Order("paid"),
                Order("pending", PaymentStatuses.Pending), Order("refunding", PaymentStatuses.Refunding),
                Order("refunded", PaymentStatuses.Refunded), Order("other", day: Day.AddDays(1)),
                Order("", customRequestId: guest.Id), Order("", customRequestId: sameAddress.Id));
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string link = $"{Studio}?pickupDayId={dayId}&audience={CampaignAudiences.PaidCustomers}";
        (await owner.GetStringAsync(link)).Should().Contain("Send this to 2 customers with paid orders?");
        WebUtility.HtmlDecode(await owner.GetStringAsync("/Owner/PickupDates")).Should().Contain(link);
        WebUtility.HtmlDecode(await owner.GetStringAsync($"/Owner/Orders?pickupDate={Day:yyyy-MM-dd}")).Should().Contain(link);

        (await SendAsync(owner, dayId)).StatusCode.Should().Be(HttpStatusCode.Redirect);

        email.Sent.Select(m => m.To).Should().BeEquivalentTo("paid@example.com", "guest@example.com");
        EmailMessage sent = email.Sent.Single(m => m.To == "paid@example.com");
        foreach (string? body in new[] { sent.Html, sent.PlainText })
        {
            body.Should().Contain("The door code is 1234.")
                .And.Contain("https://localhost/Orders")
                .And.Contain("you have a paid Airbase Bakery order", Exactly.Once())
                .And.NotContain("nsubscribe").And.NotContain("signed up").And.NotContain("Classic Roll")
                .And.NotContain("Order by").And.NotContainEquivalentOf("refund");
        }

        email.Sent.Single(m => m.To == "guest@example.com").Html.Should()
            .Contain("https://localhost/CustomOrder/guest-token", "a guest has no account to sign in to");
        EmailCampaign campaign = await factory.QueryDbAsync(db => db.EmailCampaigns.Include(c => c.PickupDay).SingleAsync());
        campaign.Audience.Should().Be(CampaignAudiences.PaidCustomers);
        campaign.SentCount.Should().Be(2);
        campaign.PickupDay!.AnnouncementSentAt.Should().BeNull("the date was not announced to subscribers");
        WebUtility.HtmlDecode(await owner.GetStringAsync(Studio)).Should().Contain("Paid customers ·");
    }

    [Test]
    public async Task PaidCustomersNeedAPickupDate()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        foreach (string handler in new[] { "SendCampaign", "SendTest" })
        {
            HttpResponseMessage response = await SendAsync(owner, null, handler);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await response.Content.ReadAsStringAsync()).Should().Contain("Choose the pickup date these customers paid for.");
        }

        email.Sent.Should().BeEmpty();
        (await factory.QueryDbAsync(db => db.EmailCampaigns.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task TestEmailMatchesThePaidCustomerEmail()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        int dayId = await SeedDayAsync(factory, Day);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await SendAsync(owner, dayId, "SendTest");

        email.Sent.Should().ContainSingle().Which.Html.Should()
            .Contain("you have a paid Airbase Bakery order").And.NotContain("nsubscribe").And.NotContain("Classic Roll");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ThePickupInfoIsLeftOutOnlyForThoseWithNothingButAPrivatePickup(bool alsoNormal)
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        int dayId = await SeedDayAsync(factory, Day);
        await factory.WithDbAsync(async db =>
        {
            db.Users.Add(User("paid", "paid@example.com"));
            var request = new CustomRequest { CustomerId = "paid", ApprovedPickupWindow = "5:00 PM", ApprovedPickupLocation = "Side gate" };
            db.CustomRequests.Add(request);
            await db.SaveChangesAsync();
            db.Orders.Add(Order("paid", customRequestId: request.Id));
            await db.SaveChangesAsync();
            if (alsoNormal)
            {
                db.Orders.Add(Order("paid"));
                await db.SaveChangesAsync();
            }
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await factory.WithDbAsync(db => db.PickupDays.ExecuteUpdateAsync(s => s.SetProperty(d => d.Location, "Front gate on Elm")));

        await SendAsync(owner, dayId);

        email.Sent.Should().ContainSingle().Which.Html!.Contains("Front gate on Elm").Should().Be(alsoNormal);
    }

    [TestCase(0)]
    [TestCase(-1)]
    public async Task CustomersCanBeEmailedAfterOrdersCloseAndAfterPickup(int daysFromToday)
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        DateTimeOffset bakeryNow = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/London"));
        DateOnly day = DateOnly.FromDateTime(bakeryNow.DateTime).AddDays(daysFromToday);
        int dayId = await SeedDayAsync(factory, day, cutoff: day.AddDays(-2));
        await factory.WithDbAsync(async db =>
        {
            db.Users.Add(User("paid", "paid@example.com"));
            db.Orders.Add(Order("paid", day: day));
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync($"{Studio}?pickupDayId={dayId}&audience={CampaignAudiences.PaidCustomers}")).Should()
            .Contain("Send this to 1 customer with a paid order?");

        await SendAsync(owner, dayId);

        email.Sent.Should().ContainSingle().Which.To.Should().Be("paid@example.com");
    }

    private static IdentityUser User(string id, string email) => new(email) { Id = id, Email = email };

    private static Order Order(
        string customerId,
        string status = PaymentStatuses.Paid,
        DateOnly? day = null,
        int? customRequestId = null) => new()
    {
        CustomerId = customerId,
        PickupDate = day ?? Day,
        PaymentStatus = status,
        CustomRequestId = customRequestId,
        CreatedAt = DateTimeOffset.UtcNow,
        Items = [new OrderItem { ProductName = "Classic Roll", UnitPriceCents = 500, Quantity = 1 }]
    };

    private static async Task<int> SeedDayAsync(StoreFactory factory, DateOnly date, DateOnly? cutoff = null)
    {
        var day = new PickupDay
        {
            Date = date, IsPublished = true, OrderCutoffDate = cutoff ?? date.AddDays(-1),
            Items = [new PickupDayItem { Product = new Product { Name = "Classic Roll", PriceCents = 500, IsAvailable = true, ImagePath = "roll.png" } }]
        };
        await factory.WithDbAsync(async db =>
        {
            db.PickupDays.Add(day);
            await db.SaveChangesAsync();
        });
        return day.Id;
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient owner, int? dayId, string handler = "SendCampaign") =>
        owner.PostFormAsync(
            Studio,
            new Dictionary<string, string>
            {
                ["Compose.Audience"] = CampaignAudiences.PaidCustomers,
                ["Compose.PickupDayId"] = dayId?.ToString() ?? string.Empty,
                ["Compose.Words.Subject"] = "Pickup update",
                ["Compose.Words.Body"] = "The door code is 1234.",
                ["Compose.TestRecipient"] = "me@example.com",
                ["Compose.IncludeMenu"] = "true",
                ["Compose.IncludePickupInfo"] = "true"
            },
            $"{Studio}?handler={handler}");
}
