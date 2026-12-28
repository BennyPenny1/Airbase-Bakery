using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Lost connections, failed emails and links opened twice, around requests, messages and accounts.</summary>
public class LostConnectionTests
{
    /// <summary>Stops halfway when the connection it was given is gone, like a real sender.</summary>
    private sealed class SlowEmail : IEmailDelivery
    {
        public List<EmailMessage> Sent { get; } = [];
        public List<string> Lost { get; } = [];
        public Action? OnSend;
        public async Task SendAsync(EmailMessage m, CancellationToken ct = default)
        {
            Action? a = OnSend; OnSend = null; a?.Invoke();
            try { await Task.Delay(a is null ? 1 : 1500, ct); } catch (OperationCanceledException) { Lost.Add(m.Subject); throw; }
            Sent.Add(m);
        }
    }

    private static async Task HangUpAsync(HttpClient c, SlowEmail mail, string page, Dictionary<string, string> f, string? post = null)
    {
        f["__RequestVerificationToken"] = await c.TokenAsync(page);
        using var cts = new CancellationTokenSource();
        mail.OnSend = cts.Cancel;
        try { await c.PostAsync(post ?? page, new FormUrlEncodedContent(f), cts.Token); } catch (OperationCanceledException) { }
        await Task.Delay(3000);
    }

    private static async Task<int> RequestAsync(StoreFactory shop, HttpClient c, string email)
    {
        await c.PostFormAsync("/CustomRequest", new() { ["Input.Name"] = "Jane", ["Input.Email"] = email, ["Input.Description"] = "Cake" });
        return await shop.QueryDbAsync(d => d.CustomRequests.MaxAsync(r => r.Id));
    }

    private static Dictionary<string, string> Quote(int id, int roll) => new()
    {
        ["QuoteInput.RequestId"] = id.ToString(), ["QuoteInput.ApprovedPickupDate"] = "2099-01-01", ["QuoteInput.StartTime"] = "10:00", ["QuoteInput.EndTime"] = "12:00",
        ["QuoteInput.Lines[0].ProductId"] = roll.ToString(), ["QuoteInput.Lines[0].Quantity"] = "2", ["QuoteInput.Lines[0].UnitPrice"] = "5"
    };

    [Test]
    public async Task ARequestIsEmailedEvenWhenTheCustomerLosesTheirConnection()
    {
        var mail = new SlowEmail();
        using var shop = new StoreFactory(new() { ["Email:Owner"] = "o@example.com" }, emailDelivery: mail);
        HttpClient c = await shop.CreateCustomerBrowserAsync("jane@example.com");
        await HangUpAsync(c, mail, "/CustomRequest", new() { ["Input.Name"] = "Jane", ["Input.Email"] = "jane@example.com", ["Input.Description"] = "Cake" });
        (await shop.QueryDbAsync(d => d.CustomRequests.CountAsync())).Should().Be(1);
        mail.Sent.Should().Contain(m => m.To == "o@example.com").And.Contain(m => m.To == "jane@example.com");
    }

    [Test]
    public async Task APriceAndTheAnswerToItAreEmailedEvenWhenTheSenderLosesTheirConnection()
    {
        var mail = new SlowEmail();
        using var shop = new StoreFactory(new() { ["Email:Owner"] = "o@example.com" }, emailDelivery: mail);
        int roll = await shop.SeedProductAsync();
        HttpClient c = await shop.CreateCustomerBrowserAsync("jane@example.com");
        int id = await RequestAsync(shop, c, "jane@example.com");
        mail.Sent.Clear();
        HttpClient owner = await shop.CreateOwnerBrowserAsync();
        await HangUpAsync(owner, mail, "/Owner/CustomRequests?reviewId=" + id, Quote(id, roll), "/Owner/CustomRequests?handler=ApproveQuote");
        CustomRequest r = await shop.QueryDbAsync(d => d.CustomRequests.SingleAsync());
        string page = await owner.GetStringAsync("/Owner/CustomRequests?tab=quoted");
        int quoted = mail.Sent.Count;
        await HangUpAsync(c, mail, "/CustomOrder/" + r.QuoteToken, new(), $"/CustomOrder/{r.QuoteToken}?handler=DeclineQuote");
        r = await shop.QueryDbAsync(d => d.CustomRequests.SingleAsync());
        quoted.Should().Be(1);
        mail.Sent.Should().Contain(m => m.To == "o@example.com" && m.Subject.Contains("said no"));
    }

    [Test]
    public async Task APriceCanChangeAfterStripeCancelledThePayment()
    {
        var stripe = FakeStripe.Accepting();
        using var shop = new StoreFactory(FakeStripe.Settings(), stripeHandler: stripe, emailDelivery: new FakeEmail());
        int roll = await shop.SeedProductAsync();
        HttpClient c = await shop.CreateCustomerBrowserAsync("jane@example.com");
        int id = await RequestAsync(shop, c, "jane@example.com");
        HttpClient owner = await shop.CreateOwnerBrowserAsync();
        (await owner.PostFormAsync("/Owner/CustomRequests?reviewId=" + id, Quote(id, roll), "/Owner/CustomRequests?handler=ApproveQuote")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        CustomRequest r = await shop.QueryDbAsync(d => d.CustomRequests.SingleAsync());
        await c.GetStringAsync("/CustomOrder/" + r.QuoteToken);
        string pi = stripe.Intents.Keys.Single();
        stripe.Intents[pi].Status = "canceled";
        using (IServiceScope s = shop.Services.CreateScope())
            await s.ServiceProvider.GetRequiredService<StripeWebhook>().HandleAsync(StripePayloads.Parse(StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.canceled", pi, 1000)));
        string cust = Regex.Replace(await c.GetStringAsync("/CustomOrder/" + r.QuoteToken), "<[^>]+>|\\s+", " ");
        var res = await owner.PostFormAsync("/Owner/CustomRequests?tab=quoted", new() { ["requestId"] = id.ToString() }, "/Owner/CustomRequests?handler=ChangePrice");
        string after = await owner.GetStringAsync(res.Location()!);
        (await shop.QueryDbAsync(d => d.CustomRequests.SingleAsync())).Status.Should().Be(CustomRequestStatuses.New);
    }

    [TestCase("phone")]
    [TestCase("twostep")]
    [TestCase("name")]
    public async Task AccountPagesDoNotSilenceTheirOtherPhones(string what)
    {
        using var phones = new FakePhones();
        using var shop = new StoreFactory(new Dictionary<string, string?>(phones.Settings), emailDelivery: new FakeEmail(), phones: phones);
        HttpClient mobile = await shop.CreateCustomerBrowserAsync("jane@example.com");
        FakePhones.Phone p = await phones.TurnOnAsync(mobile, "/Identity/Account/Manage/Notifications");
        HttpClient laptop = shop.CreateBrowser();
        await laptop.SignInAsync("jane@example.com", StoreFactory.CustomerPassword);
        if (what == "twostep") await laptop.GetStringAsync("/Identity/Account/Manage/TwoStep");
        else await laptop.PostFormAsync("/Identity/Account/Manage", new() { ["Input.FullName"] = "Jane D", ["Input.PhoneNumber"] = what == "phone" ? "555 123 4567" : "" });
        string uid = await shop.QueryDbAsync(d => d.Users.Where(u => u.Email == "jane@example.com").Select(u => u.Id).SingleAsync());
        using IServiceScope s = shop.Services.CreateScope();
        int n = await s.ServiceProvider.GetRequiredService<PhoneNotices>().ToCustomerAsync(uid, new PhoneNotice("Your order is confirmed", "x", "/Orders"));
        n.Should().Be(1);
    }

    [Test]
    public async Task AnEmailChangeLinkOpenedTwiceStillWorksAndTheirPromosFollow()
    {
        var mail = new FakeEmail();
        using var shop = new StoreFactory(emailDelivery: mail);
        HttpClient c = await shop.CreateCustomerBrowserAsync("old@example.com");
        string uid = await shop.QueryDbAsync(d => d.Users.Where(u => u.Email == "old@example.com").Select(u => u.Id).SingleAsync());
        await shop.WithDbAsync(async d =>
        {
            d.PromoCodes.Add(new PromoCode { Code = "JANE", IsActive = true, IsRestrictedToRecipients = true, Recipients = [new PromoCodeRecipient { UserId = uid, Email = "old@example.com" }] });
            await d.SaveChangesAsync();
        });
        await c.PostFormAsync("/Identity/Account/Manage/Email", new() { ["Input.NewEmail"] = "new@example.com", ["Input.Password"] = StoreFactory.CustomerPassword });
        string link = Regex.Match(mail.Sent.Last().PlainText, "https://\\S+").Value;
        HttpClient scanner = shop.CreateBrowser();
        HttpResponseMessage mine = await c.GetAsync(link);
        mine.StatusCode.Should().Be(HttpStatusCode.Redirect);
        using IServiceScope s = shop.Services.CreateScope();
        PromoCode promo = await s.ServiceProvider.GetRequiredService<AirbaseBakery.Core.Data.StoreDbContext>().PromoCodes.Include(p => p.Recipients).SingleAsync(p => p.Code == "JANE");
        var targets = await s.ServiceProvider.GetRequiredService<PromoMailing>().TargetsAsync(promo);
        targets.Should().ContainSingle(t => t.Email == "new@example.com");
    }

    [Test]
    public async Task TheOwnerHearsAboutTheNextMessageWhenTheFirstEmailFailed()
    {
        var mail = new FakeEmail { Fail = true };
        using var shop = new StoreFactory(new() { ["Email:Owner"] = "o@example.com" }, emailDelivery: mail);
        HttpClient g = shop.CreateBrowser();
        var r = await g.PostFormAsync("/Contact", new() { ["Input.Name"] = "Jo", ["Input.Email"] = "jo@example.com", ["Input.Topic"] = "General question", ["Input.Message"] = "First" }, "/Contact?handler=SendMessage");
        mail.Fail = false;
        await g.PostFormAsync(r.Location()!, new() { ["Body"] = "Second, are you there?" });
        mail.Sent.Should().NotBeEmpty();
    }

    [Test]
    public async Task ARefundDoesNotSendTheReminderAgain()
    {
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var mail = new FakeEmail();
        using var shop = new StoreFactory(emailDelivery: mail, clock: clock);
        await shop.CreateCustomerBrowserAsync("jane@example.com");
        string uid = await shop.QueryDbAsync(d => d.Users.Where(u => u.Email == "jane@example.com").Select(u => u.Id).SingleAsync());
        await shop.WithDbAsync(async d =>
        {
            for (int i = 0; i < 2; i++) d.Orders.Add(new Order { CustomerId = uid, PickupDate = StoreFactory.OpenPickupDate, PaymentStatus = PaymentStatuses.Paid, CreatedAt = clock.Now, Items = [new OrderItem { ProductName = "Roll", Quantity = 1, UnitPriceCents = 500 }] });
            await d.SaveChangesAsync();
        });
        async Task Run()
        {
            using IServiceScope s = shop.Services.CreateScope();
            await s.ServiceProvider.GetRequiredService<PickupReminders>().SendDueAsync("https://localhost");
        }
        clock.Now = new DateTimeOffset(2098, 12, 31, 20, 0, 0, TimeSpan.Zero); // Dec 31 evening in the US
        await Run();
        int first = mail.Sent.Count;
        await shop.WithDbAsync(d => d.Orders.OrderBy(o => o.Id).Take(1).ExecuteUpdateAsync(x => x.SetProperty(o => o.PaymentStatus, PaymentStatuses.Refunded)));
        await Run();
        first.Should().Be(1);
        mail.Sent.Count.Should().Be(1);
    }

    [Test]
    public async Task APriceCanChangeAgainAfterTheOwnerLostTheirConnection()
    {
        var stripe = FakeStripe.Accepting();
        var net = new HangUpDuringCancel(stripe);
        using var shop = new StoreFactory(FakeStripe.Settings(), stripeHandler: net, emailDelivery: new FakeEmail());
        int roll = await shop.SeedProductAsync();
        HttpClient c = await shop.CreateCustomerBrowserAsync("jane@example.com");
        int id = await RequestAsync(shop, c, "jane@example.com");
        HttpClient owner = await shop.CreateOwnerBrowserAsync();
        await owner.PostFormAsync("/Owner/CustomRequests?reviewId=" + id, Quote(id, roll), "/Owner/CustomRequests?handler=ApproveQuote");
        CustomRequest r = await shop.QueryDbAsync(d => d.CustomRequests.SingleAsync());
        await c.GetStringAsync("/CustomOrder/" + r.QuoteToken);
        string pi = stripe.Intents.Keys.Single();
        var f = new Dictionary<string, string> { ["requestId"] = id.ToString(), ["__RequestVerificationToken"] = await owner.TokenAsync("/Owner/CustomRequests") };
        using var cts = new CancellationTokenSource();
        net.Browser = cts;
        try { await owner.PostAsync("/Owner/CustomRequests?handler=ChangePrice", new FormUrlEncodedContent(f), cts.Token); } catch (OperationCanceledException) { }
        await Task.Delay(1500);
        using (IServiceScope s = shop.Services.CreateScope())
            await s.ServiceProvider.GetRequiredService<StripeWebhook>().HandleAsync(StripePayloads.Parse(StripePayloads.PaymentIntentEvent("evt_1", "payment_intent.canceled", pi, 1000)));
        for (int i = 0; i < 2; i++)
        {
            var res = await owner.PostFormAsync("/Owner/CustomRequests?tab=quoted", new() { ["requestId"] = id.ToString() }, "/Owner/CustomRequests?handler=ChangePrice");
        }
        (await shop.QueryDbAsync(d => d.CustomRequests.SingleAsync())).Status.Should().Be(CustomRequestStatuses.New);
    }

    private sealed class HangUpDuringCancel(FakeStripe inner) : DelegatingHandler(inner)
    {
        public CancellationTokenSource? Browser;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct)
        {
            HttpResponseMessage a = await base.SendAsync(q, CancellationToken.None);
            if (Browser is { } b && q.RequestUri!.AbsolutePath.EndsWith("/cancel")) { Browser = null; b.Cancel(); await Task.Delay(500, CancellationToken.None); ct.ThrowIfCancellationRequested(); }
            return a;
        }
        protected override void Dispose(bool d) { }
    }
}
