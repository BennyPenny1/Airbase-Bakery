using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

public class EmailSampleTests
{
    private const string Studio = "/Owner/Emails";
    private const string Inbox = "bakery@example.com";

    private static StoreFactory Create(FakeEmail email, string origin = "https://shop.example") => new(
        new Dictionary<string, string?> { ["Email:Owner"] = Inbox, ["Stripe:PublicOrigin"] = origin },
        emailDelivery: email);

    private static Task<HttpResponseMessage> SendSampleAsync(HttpClient owner, string key) =>
        owner.PostFormAsync(Studio, new Dictionary<string, string> { ["key"] = key }, $"{Studio}?handler=SendSample");

    [Test]
    public async Task OwnerCanSendThemselvesEveryCustomerEmailWithTheirLogo()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            StoreDbContext db = scope.ServiceProvider.GetRequiredService<StoreDbContext>();
            db.SiteThemes.Add(new SiteTheme { LogoImagePath = "my-logo.png" });
            await db.SaveChangesAsync();
        }

        foreach (EmailSample sample in EmailSamples.All)
        {
            await SendSampleAsync(owner, sample.Key);
        }

        email.Sent.Should().HaveCount(EmailSamples.All.Count);
        email.Sent.Should().OnlyContain(m =>
            m.To == Inbox &&
            m.Subject.StartsWith("[Sample] ") &&
            m.Html!.Contains("https://shop.example/brand/logo.png?v=") &&
            !m.Html.Contains("{{"));

        email.Sent.Clear();
        (await SendSampleAsync(owner, "refund")).Location().Should().Contain("sample=refund").And.EndWith("#samples");
        email.Sent.Should().ContainSingle().Which.Subject.Should().Contain("Refund");
    }

    [Test]
    public async Task EmailsLeaveOutTheLogoWhenMailAppsCouldNotLoadIt()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email, "https://localhost:7062");
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await SendSampleAsync(owner, "order-confirmed");

        email.Sent.Should().NotBeEmpty().And.OnlyContain(m => !m.Html!.Contains("<img"));
    }

    [Test]
    public async Task CustomersCannotRequestSamples()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("customer@example.com", fullName: "Cam Customer");

        await customer.PostFormAsync("/Contact", new Dictionary<string, string> { ["key"] = "refund" }, $"{Studio}?handler=SendSample");

        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task PromoTestGoesOnlyToTheOwnerAndSavesNothing()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await owner.PostFormAsync(
            "/Owner/Promos",
            new Dictionary<string, string>
            {
                ["Input.Code"] = "winter",
                ["Input.DiscountType"] = "percent",
                ["Input.Value"] = "15",
                ["Input.EmailSubject"] = "Take {{Discount}}",
                ["Input.EmailBody"] = "Use <b>{{Code}}</b>"
            },
            "/Owner/Promos?handler=SendTest");

        var sent = email.Sent.Should().ContainSingle().Subject;
        sent.To.Should().Be(Inbox);
        sent.Subject.Should().Be("[Test] Take 15% off");
        sent.Html.Should().Contain("&lt;b&gt;WINTER&lt;/b&gt;");
        using IServiceScope scope = factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<StoreDbContext>().PromoCodes.AnyAsync()).Should().BeFalse();
    }
}
