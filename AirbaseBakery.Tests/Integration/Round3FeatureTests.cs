using System.Net;
using System.Net.Http.Json;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

[Category("Integration")]
public class Round3FeatureTests
{
    [Test]
    public async Task OrderConfirmationIsTamperProofAuthorizesCorrectlyAndVerifiesForOwner()
    {
        using var factory = new StoreFactory();
        HttpClient alice = factory.CreateBrowser();
        await alice.RegisterAsync("alice-conf@example.com", fullName: "Alice Baker");
        HttpClient bob = factory.CreateBrowser();
        await bob.RegisterAsync("bob-conf@example.com", fullName: "Bob Buyer");
        string aliceId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "alice-conf@example.com").Select(u => u.Id).SingleAsync());

        int orderId = 0;
        await factory.WithDbAsync(async db =>
        {
            var order = new Order
            {
                CustomerId = aliceId,
                PickupDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5),
                CreatedAt = DateTimeOffset.UtcNow,
                PaymentStatus = PaymentStatuses.Paid,
                FulfillmentStatus = FulfillmentStatuses.Pending,
                Items = [new OrderItem { ProductName = "Classic Roll", Quantity = 4, UnitPriceCents = 500, LineTotalCents = 2000 }]
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            orderId = order.Id;
        });

        string confirmHtml = await alice.GetStringAsync($"/Orders/Confirmation/{orderId}");
        confirmHtml.Should().Contain($"Order #{orderId}").And.Contain("<svg").And.Contain("Have this open at pickup");

        string code = await factory.QueryDbAsync(db => db.Orders.Where(o => o.Id == orderId).Select(o => o.ConfirmationCode!).SingleAsync());
        code.Should().StartWith("AB-");

        // Another customer cannot view Alice's confirmation (it looks like no such order)
        HttpResponseMessage bobRes = await bob.GetAsync($"/Orders/Confirmation/{orderId}");
        bobRes.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Owner verifies valid code and marks picked up
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        string verifiedHtml = await owner.GetStringAsync($"/Owner/VerifyOrder?id={orderId}&code={Uri.EscapeDataString(code)}");
        verifiedHtml.Should().Contain("This is a real order").And.Contain("Alice Baker").And.Contain("This is a real order");

        // Scanning the QR code fills in the box, so it reads as a search
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Order order = await scope.ServiceProvider.GetRequiredService<AirbaseBakery.Core.Data.StoreDbContext>().Orders.Include(o => o.Items).SingleAsync(o => o.Id == orderId);
            string scanned = await scope.ServiceProvider.GetRequiredService<OrderConfirmationService>().BuildVerificationUrlAsync(order, "https://localhost");
            (await owner.GetStringAsync(new Uri(scanned).PathAndQuery)).Should().Contain($"name=\"code\" value=\"{code}\"");
        }

        // Tampered code fails verification
        string tamperedHtml = await owner.GetStringAsync($"/Owner/VerifyOrder?id={orderId}&code=AB-ZZZZ-ZZZZ");
        tamperedHtml.Should().Contain("This code doesn't match an order");

        using HttpResponseMessage markRes = await owner.PostFormAsync(
            $"/Owner/VerifyOrder?id={orderId}&code={Uri.EscapeDataString(code)}",
            new Dictionary<string, string>
            {
                ["orderId"] = orderId.ToString(),
                ["code"] = code
            },
            "/Owner/VerifyOrder?handler=MarkPickedUp");
        markRes.StatusCode.Should().Be(HttpStatusCode.Redirect);

        string status = await factory.QueryDbAsync(db => db.Orders.Where(o => o.Id == orderId).Select(o => o.FulfillmentStatus).SingleAsync());
        status.Should().Be(FulfillmentStatuses.Collected);

        // A picked-up order no longer asks for its code.
        (await alice.GetStringAsync($"/Orders/Confirmation/{orderId}")).Should()
            .Contain("Picked up. Thank you!")
            .And.NotContain("Have this open at pickup")
            .And.NotContain(code);
    }

    [Test]
    public async Task TargetedPromoRestrictsRedemptionToSelectedRecipient()
    {
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: FakeStripe.Accepting());
        int rollId = await factory.SeedProductAsync("Promo Roll", 600);
        HttpClient vip = factory.CreateBrowser();
        await vip.RegisterAsync("vip@example.com", fullName: "VIP Guest");
        HttpClient other = factory.CreateBrowser();
        await other.RegisterAsync("other@example.com", fullName: "Other Guest");

        string vipId = await factory.QueryDbAsync(db => db.Users.Where(u => u.Email == "vip@example.com").Select(u => u.Id).SingleAsync());

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        using HttpResponseMessage createPromo = await owner.PostFormAsync(
            "/Owner/Promos",
            new Dictionary<string, string>
            {
                ["Input.Code"] = "VIPONLY",
                ["Input.DiscountType"] = "percent",
                ["Input.Value"] = "25",
                ["Input.RecipientUserIds"] = vipId
            },
            "/Owner/Promos?handler=Create");
        createPromo.StatusCode.Should().Be(HttpStatusCode.Redirect, await createPromo.Content.ReadAsStringAsync());

        // Non-recipient is blocked
        await other.AddToCartAsync(rollId, 1);
        HttpResponseMessage otherCheckout = await other.PostFormAsync(
            "/Cart",
            new Dictionary<string, string>
            {
                ["PickupDate"] = "2099-01-01",
                ["PromoCode"] = "VIPONLY"
            },
            "/Cart?handler=Checkout");
        (await otherCheckout.Content.ReadAsStringAsync()).Should().Contain("reserved for specific customers");

        // Selected VIP recipient succeeds
        await vip.AddToCartAsync(rollId, 1);
        HttpResponseMessage vipCheckout = await vip.PostFormAsync(
            "/Cart",
            new Dictionary<string, string>
            {
                ["PickupDate"] = "2099-01-01",
                ["PromoCode"] = "VIPONLY"
            },
            "/Cart?handler=Checkout");
        vipCheckout.StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Test]
    public async Task CustomDateQuotePastPaymentCutoffAutoExpires()
    {
        using var factory = new StoreFactory();
        int rollId = await factory.SeedProductAsync("Event Roll", 500);

        string token = "expired-quote-token-test-123";
        await factory.WithDbAsync(async db =>
        {
            var order = new Order
            {
                CustomerId = "guest:late@example.com",
                PickupDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5),
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-5),
                PaymentStatus = PaymentStatuses.Pending,
                IsCustomOrder = true,
                Items = [new OrderItem { ProductId = rollId, ProductName = "Event Roll", Quantity = 6, UnitPriceCents = 500, LineTotalCents = 3000 }]
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();

            db.CustomRequests.Add(new CustomRequest
            {
                Name = "Late Buyer",
                Email = "late@example.com",
                RequestType = CustomRequestTypes.CustomDate,
                Status = CustomRequestStatuses.Quoted,
                QuoteToken = token,
                OrderId = order.Id,
                PaymentCutoffDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2),
                Description = "Birthday brunch"
            });
            await db.SaveChangesAsync();
        });

        string html = await factory.CreateBrowser().GetStringAsync($"/CustomOrder/{token}");
        html.Should().Contain("expired").And.Contain("cancelled by itself");

        string reqStatus = await factory.QueryDbAsync(db => db.CustomRequests.Where(r => r.QuoteToken == token).Select(r => r.Status).SingleAsync());
        reqStatus.Should().Be(CustomRequestStatuses.Expired);
    }

    private static async Task<(int OrderId, string Token)> SeedQuoteAsync(StoreFactory factory, string paymentStatus, int cutoffInDays)
    {
        string token = "quote-" + Guid.NewGuid().ToString("N");
        int orderId = 0;
        await factory.WithDbAsync(async db =>
        {
            var request = new CustomRequest
            {
                Name = "Gail Guest", Email = "gail@example.com", Description = "Birthday brunch",
                RequestType = CustomRequestTypes.CustomDate, Status = CustomRequestStatuses.Quoted, QuoteToken = token,
                PaymentCutoffDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(cutoffInDays)
            };
            db.CustomRequests.Add(request);
            await db.SaveChangesAsync();
            var order = new Order
            {
                CustomerId = "guest:gail@example.com", IsCustomOrder = true, CustomRequestId = request.Id,
                PickupDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(6), CreatedAt = DateTimeOffset.UtcNow,
                PaymentStatus = paymentStatus, StripePaymentIntentId = "pi_quote",
                Items = [new OrderItem { ProductName = "Event Roll", Quantity = 6, UnitPriceCents = 500, LineTotalCents = 3000 }]
            };
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            request.OrderId = order.Id;
            await db.SaveChangesAsync();
            orderId = order.Id;
        });
        return (orderId, token);
    }

    [TestCase("requires_payment_method", "canceled", CustomRequestStatuses.Expired)]
    [TestCase("processing", "processing", CustomRequestStatuses.Quoted)]
    public async Task ExpiringAQuoteClosesItsStripePaymentUnlessOneIsInFlight(string before, string after, string expected)
    {
        FakeStripe stripe = FakeStripe.Accepting();
        using var factory = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe);
        (int orderId, string token) = await SeedQuoteAsync(factory, PaymentStatuses.Pending, cutoffInDays: -2);
        stripe.Intents["pi_quote"] = new FakeStripe.Intent
        {
            Id = "pi_quote", Amount = 3000, OrderId = orderId.ToString(), Status = before
        };

        string html = await factory.CreateBrowser().GetStringAsync($"/CustomOrder/{token}");

        stripe.Intents["pi_quote"].Status.Should().Be(after);
        html.Should().NotContain("data-client-secret");
        string status = await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.Status).SingleAsync());
        status.Should().Be(expected);
    }

    [Test]
    public async Task GuestCustomOrderGetsAConfirmationThatStaysValidAfterSigningIn()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        (int orderId, string token) = await SeedQuoteAsync(factory, PaymentStatuses.Paid, cutoffInDays: 3);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<OrderNotifications>()
                .RetryUnsentConfirmationsAsync(DateOnly.FromDateTime(DateTime.UtcNow), "https://shop.example");
        }

        var sent = email.Sent.Should().ContainSingle(m => m.To == "gail@example.com").Subject;
        string code = await factory.QueryDbAsync(db => db.Orders.Select(o => o.ConfirmationCode!).SingleAsync());
        sent.PlainText.Should().Contain(code).And.Contain($"https://shop.example/CustomOrder/{token}");

        HttpClient gail = factory.CreateBrowser();
        await gail.RegisterAsync("gail@example.com", fullName: "Gail Guest");
        (await gail.GetStringAsync($"/CustomOrder/{token}")).Should().Contain(code).And.Contain("<svg");
        (await factory.QueryDbAsync(db => db.Orders.Select(o => o.CustomerId).SingleAsync())).Should().NotStartWith("guest:");

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync($"/Owner/VerifyOrder?id={orderId}&code={code}")).Should().Contain("This is a real order");
    }

    [Test]
    public async Task ForgotPasswordEmailsAWorkingLinkOnTheConfiguredSite()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(
            new Dictionary<string, string?> { ["Stripe:PublicOrigin"] = "https://shop.example" },
            emailDelivery: email);
        await factory.CreateBrowser().RegisterAsync("forgetful@example.com", fullName: "Fay Forgetful");
        HttpClient visitor = factory.CreateBrowser();
        await visitor.PostFormAsync(
            "/Identity/Account/ForgotPassword",
            new Dictionary<string, string> { ["Input.Email"] = "forgetful@example.com" });

        var message = email.Sent.Should().ContainSingle(m => m.Subject.Contains("Reset your password")).Subject;
        string link = System.Text.RegularExpressions.Regex.Match(message.PlainText, @"https://shop\.example(/Identity/Account/ResetPassword\S+)").Groups[1].Value;
        link.Should().NotBeEmpty();
        string code = await factory.CreateBrowser().GetStringAsync(link);
        string token = WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(code, "name=\"Input.Code\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        using HttpResponseMessage reset = await visitor.PostFormAsync(
            link,
            new Dictionary<string, string>
            {
                ["Input.Email"] = "forgetful@example.com", ["Input.Code"] = token,
                ["Input.Password"] = "Brand-New-Pass1!", ["Input.ConfirmPassword"] = "Brand-New-Pass1!"
            });
        reset.Location().Should().Contain("ResetPasswordConfirmation");

        using HttpResponseMessage mangled = await visitor.GetAsync("/Identity/Account/ResetPassword?code=%%%");
        mangled.StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Test]
    public async Task PromoEmailToEveryoneSkipsPeopleWhoUnsubscribed()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: email);
        await factory.SeedProductAsync(); // an offer waits until something can be ordered
        await factory.WithDbAsync(async db =>
        {
            db.PickupSubscribers.Add(new PickupSubscriber { Email = "in@example.com", UnsubscribeToken = "tok-in" });
            db.PickupSubscribers.Add(new PickupSubscriber { Email = "out@example.com", UnsubscribeToken = "tok-out", IsSubscribed = false, UnsubscribedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync(
            "/Owner/Promos",
            new Dictionary<string, string>
            {
                ["Input.Code"] = "ROLLS10", ["Input.DiscountType"] = "percent", ["Input.Value"] = "10", ["Input.SendEmail"] = "true"
            },
            "/Owner/Promos?handler=Create");

        email.Sent.Should().NotContain(m => m.To == "out@example.com");
        email.Sent.Should().ContainSingle(m => m.To == "in@example.com")
            .Which.PlainText.Should().Contain("ROLLS10").And.Contain("Unsubscribe?token=tok-in").And.NotContain("off off");
    }

    [Test]
    public async Task RegistrationSavesFullNameAndProfileCanUpdateIt()
    {
        using var factory = new StoreFactory();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("named@example.com", fullName: "Jordan Miles");

        string saved = await factory.QueryDbAsync(db => db.CustomerProfiles.Select(p => p.FullName).SingleAsync());
        saved.Should().Be("Jordan Miles");

        using HttpResponseMessage update = await customer.PostFormAsync(
            "/Identity/Account/Manage",
            new Dictionary<string, string>
            {
                ["Input.FullName"] = "Jordan M. Miles",
                ["Input.PhoneNumber"] = "555-0199"
            });
        update.StatusCode.Should().Be(HttpStatusCode.Redirect);

        string updated = await factory.QueryDbAsync(db => db.CustomerProfiles.Select(p => p.FullName).SingleAsync());
        updated.Should().Be("Jordan M. Miles");
    }

    [Test]
    public async Task MaintenanceCustomSignTextAndForgotPasswordWork()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage saveMaint = await owner.PostFormAsync(
            "/Owner/Settings",
            new Dictionary<string, string>
            {
                ["Maintenance.Enabled"] = "true",
                ["Maintenance.BackDate"] = "2099-01-15",
                ["Maintenance.Badge"] = "Holiday break",
                ["Maintenance.Heading"] = "Baking resumes soon",
                ["Maintenance.Message"] = "Taking a quick family break!",
                ["Maintenance.FooterNote"] = "happy holidays!"
            },
            "/Owner/Settings?handler=SaveMaintenance");
        saveMaint.StatusCode.Should().Be(HttpStatusCode.Redirect);

        HttpClient visitor = factory.CreateBrowser();
        string maintHtml = await visitor.GetStringAsync("/Maintenance");
        maintHtml.Should()
            .Contain("Holiday break")
            .And.Contain("Baking resumes soon")
            .And.Contain("Taking a quick family break!")
            .And.Contain("happy holidays!");

        // Disable maintenance to test ForgotPassword cleanly
        await factory.WithDbAsync(async db =>
        {
            StoreSettings settings = await db.StoreSettings.FirstAsync();
            settings.MaintenanceEnabled = false;
            await db.SaveChangesAsync();
        });

        await visitor.RegisterAsync("resetme@example.com", fullName: "Reset User");
        using HttpResponseMessage forgot = await visitor.PostFormAsync(
            "/Identity/Account/ForgotPassword",
            new Dictionary<string, string> { ["Input.Email"] = "resetme@example.com" });
        forgot.StatusCode.Should().Be(HttpStatusCode.Redirect);
        forgot.Location().Should().Contain("ForgotPasswordConfirmation");
    }
}
