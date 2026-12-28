using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.UI.Infrastructure;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Holes found by the December 2026 security audit, so they can't come back.</summary>
public class SecurityAuditTests
{
    [TestCase("/Messages/abc123", "/Messages/***")]
    [TestCase("/customorder/abc123", "/CustomOrder/***")]
    [TestCase("/calendar-feed/abc123.ics", "/calendar-feed/***")]
    [TestCase("/Messages", "/Messages")]
    [TestCase("/Catalog", "/Catalog")]
    public void PrivateCodesStayOutOfTheLog(string path, string logged) =>
        PrivateLinks.Hide(path).Should().Be(logged);

    [Test]
    public async Task OneAddressCannotMakeAccountsByTheDozen()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        var statuses = new List<HttpStatusCode>();
        for (int i = 0; i < 11; i++)
        {
            using HttpResponseMessage response = await client.PostFormAsync("/Identity/Account/Register", new Dictionary<string, string>());
            statuses.Add(response.StatusCode);
        }

        statuses.Take(10).Should().OnlyContain(s => s == HttpStatusCode.OK);
        statuses[10].Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Test]
    public async Task AStrangerCantPutSomeoneBackOnTheEmailList()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.WithDbAsync(async db =>
        {
            db.PickupSubscribers.Add(new PickupSubscriber { Email = "kim@example.com", UnsubscribeToken = "kims-link", IsSubscribed = false, UnsubscribedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        HttpClient browser = await factory.CreateCustomerBrowserAsync();

        await browser.PostFormAsync("/CustomRequest?reason=catalog", new Dictionary<string, string>
        {
            ["Input.Reason"] = "catalog", ["Input.Name"] = "Kim", ["Input.Email"] = "kim@example.com", ["Input.Description"] = "Pecan rolls", ["Input.EmailWhenOpen"] = "true"
        });
        (await factory.QueryDbAsync(db => db.PickupSubscribers.SingleAsync(s => s.Email == "kim@example.com"))).IsSubscribed.Should().BeFalse();
        email.Sent.Should().ContainSingle(m => m.To == "kim@example.com" && m.Html!.Contains("kims-link"));

        await browser.PostEmptyFormAsync("/Unsubscribe?token=kims-link&again=true", "/Unsubscribe?handler=Again&token=kims-link");
        (await factory.QueryDbAsync(db => db.PickupSubscribers.SingleAsync(s => s.Email == "kim@example.com"))).IsSubscribed.Should().BeTrue();
    }

    [Test]
    public void OneHomesIPv6AddressesCountAsOneVisitor()
    {
        static string Visitor(string address) => SecurityConfiguration.Visitor(System.Net.IPAddress.Parse(address));
        Visitor("2001:db8:1:2::1").Should().Be(Visitor("2001:db8:1:2:ffff::9")).And.NotBe(Visitor("2001:db8:1:3::1"));
        Visitor("203.0.113.7").Should().NotBe(Visitor("203.0.113.8"));
    }

    [Test]
    public async Task TheCrashPageKeepsItsProtectiveHeaders()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        await using WebApplication app = builder.Build();
        app.UseSecurityHeaders();
        app.UseExceptionHandler(error => error.Run(context => context.Response.WriteAsync("Sorry")));
        app.MapGet("/", string () => throw new InvalidOperationException("boom"));
        await app.StartAsync();

        using HttpResponseMessage crash = await app.GetTestClient().GetAsync("/");
        crash.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        crash.Headers.Contains("Content-Security-Policy").Should().BeTrue();
    }

    [Test]
    public async Task DeletingAnAccountRemovesItsRequestsButNotItsOrders()
    {
        using var factory = new StoreFactory();
        await factory.CreateBrowser().RegisterAsync("leaving@example.com");
        await factory.WithDbAsync(async db =>
        {
            string id = await db.Users.Where(u => u.Email == "leaving@example.com").Select(u => u.Id).SingleAsync();
            db.NextOrderRequests.Add(new NextOrderRequest { CustomerId = id, Name = "Lee", Email = "leaving@example.com" });
            db.CustomRequests.Add(new CustomRequest { CustomerId = id, Name = "Lee", Email = "leaving@example.com" });
            db.Orders.Add(new Order { CustomerId = id, PaymentStatus = PaymentStatuses.Paid, PickupDate = StoreFactory.OpenPickupDate });
            await db.SaveChangesAsync();
        });

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            IdentityUser user = (await users.FindByEmailAsync("leaving@example.com"))!;
            (await scope.ServiceProvider.GetRequiredService<AccountData>().DeleteAsync(user)).Succeeded.Should().BeTrue();
        }

        (await factory.QueryDbAsync(db => db.NextOrderRequests.CountAsync())).Should().Be(0);
        (await factory.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(0);
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(1);
    }

    [Test]
    public async Task ARefundThatArrivesBeforeItsPaymentIsNotLost()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(new Order
            {
                CustomerId = "x", PaymentStatus = PaymentStatuses.Pending, StripePaymentIntentId = "pi_1", PickupDate = StoreFactory.OpenPickupDate,
                Items = [new OrderItem { ProductName = "Roll", Quantity = 2, UnitPriceCents = 425 }]
            });
            await db.SaveChangesAsync();
        });
        string refund = StripePayloads.RefundEvent("evt_refund", "pi_1", 850);

        Func<Task> early = () => HandleAsync(factory, refund);
        await early.Should().ThrowAsync<InvalidOperationException>("Stripe then sends it again");
        await HandleAsync(factory, StripePayloads.PaymentIntentEvent("evt_paid", "payment_intent.succeeded", "pi_1", 850));
        await HandleAsync(factory, refund);

        (await factory.QueryDbAsync(db => db.Orders.Select(o => o.PaymentStatus).SingleAsync())).Should().Be(PaymentStatuses.Refunded);
    }

    private static async Task HandleAsync(StoreFactory factory, string payload)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<StripeWebhook>().HandleAsync(StripePayloads.Parse(payload));
    }
}
