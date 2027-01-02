using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

/// <summary>Anyone can make an account with an address that isn't theirs, so what belongs to the address waits for proof.</summary>
[Category("Integration")]
[Category("Security")]
public class EmailConfirmationTests
{
    private const string Kim = "kim@example.com";
    private FakeEmail email = null!;
    private StoreFactory shop = null!;

    [SetUp]
    public void SetUp() => shop = new StoreFactory(emailDelivery: email = new FakeEmail());

    [TearDown]
    public void TearDown() => shop.Dispose();

    private async Task<HttpClient> RegisterAsync(bool news = true)
    {
        HttpClient browser = shop.CreateBrowser();
        using HttpResponseMessage made = await browser.PostFormAsync("/Identity/Account/Register", new Dictionary<string, string>
        {
            ["Input.FullName"] = "Kim", ["Input.Email"] = Kim, ["Input.NotifyNewPickupDates"] = news ? "true" : "false",
            ["Input.Password"] = StoreFactory.CustomerPassword, ["Input.ConfirmPassword"] = StoreFactory.CustomerPassword
        });
        made.StatusCode.Should().Be(HttpStatusCode.Redirect);
        return browser;
    }

    private string NewestLink(string page)
    {
        EmailMessage message = email.Sent.Last(m => m.To == Kim && m.Html!.Contains(page + "?"));
        return new Uri(WebUtility.HtmlDecode(Regex.Match(message.Html!, $"href=\"([^\"]*{page}\\?[^\"]*)\"").Groups[1].Value)).PathAndQuery;
    }

    private Task<bool> IsConfirmedAsync() => shop.QueryDbAsync(db => db.Users.Where(u => u.Email == Kim).Select(u => u.EmailConfirmed).SingleAsync());

    private Task<bool> GetsNewsAsync() => shop.QueryDbAsync(db => db.PickupSubscribers.AnyAsync(s => s.Email == Kim && s.IsSubscribed));

    private Task SubscribeKimAsync(bool isOn = true) => shop.WithDbAsync(async db =>
    {
        db.PickupSubscribers.Add(new PickupSubscriber { Email = Kim, UnsubscribeToken = "kims", IsSubscribed = isOn, UnsubscribedAt = isOn ? null : DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    });

    [Test]
    public async Task NewsStartsOnceTheButtonBehindTheLinkIsPressed()
    {
        HttpClient kim = await RegisterAsync();
        string link = NewestLink("ConfirmEmail");
        (await kim.GetStringAsync("/Orders")).Should().Contain("Confirm your email").And.Contain(Kim);
        (await kim.GetStringAsync("/Identity/Account/Manage/Notifications")).Should().Contain("Emails start once you confirm your email.");

        HttpClient phone = shop.CreateBrowser(); // not signed in there
        (await phone.GetStringAsync(link)).Should().Contain("Yes, confirm my email");
        (await IsConfirmedAsync()).Should().BeFalse("mail programs open links to check them");
        (await GetsNewsAsync()).Should().BeFalse();

        for (int press = 0; press < 2; press++)
        {
            using HttpResponseMessage pressed = await phone.PostEmptyFormAsync(link, link);
            (await pressed.Content.ReadAsStringAsync()).Should().Contain("Your email is confirmed");
        }

        (await IsConfirmedAsync()).Should().BeTrue();
        (await GetsNewsAsync()).Should().BeTrue();
        (await kim.GetStringAsync("/Orders")).Should().NotContain("Confirm your email");
    }

    [Test]
    public async Task SomeoneWhoSaidNoToNewsStillGetsNoneAfterConfirming()
    {
        await RegisterAsync(news: false);
        await shop.ConfirmEmailAsync(Kim);
        (await GetsNewsAsync()).Should().BeFalse();
    }

    [Test]
    public async Task AMadeUpLinkConfirmsNothing()
    {
        await RegisterAsync();
        string link = NewestLink("ConfirmEmail");
        string wrong = Regex.Replace(link, "code=[^&]*", "code=QUJD");
        using HttpResponseMessage pressed = await shop.CreateBrowser().PostEmptyFormAsync(wrong, wrong);
        (await pressed.Content.ReadAsStringAsync()).Should().Contain("did not work");
        (await IsConfirmedAsync()).Should().BeFalse();
    }

    [Test]
    public async Task ANewLinkCanBeSentFromTheAccountPages()
    {
        HttpClient kim = await RegisterAsync();
        email.Sent.Clear();
        using HttpResponseMessage asked = await kim.PostFormAsync(
            "/Orders", new Dictionary<string, string> { ["returnUrl"] = "/Orders" }, "/Identity/Account/Manage/Email?handler=Confirm");
        asked.Location().Should().Be("/Orders");
        string link = NewestLink("ConfirmEmail");
        await kim.PostEmptyFormAsync(link, link);
        (await IsConfirmedAsync()).Should().BeTrue();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AStrangersAccountCannotChangeTheNewsOfTheAddress(bool kimGetsNews)
    {
        await SubscribeKimAsync(kimGetsNews);

        HttpClient stranger = await RegisterAsync(news: !kimGetsNews);
        await stranger.PostFormAsync("/Identity/Account/Manage/Notifications", new Dictionary<string, string> { ["NotifyNewPickupDates"] = kimGetsNews ? "false" : "true" });
        (await GetsNewsAsync()).Should().Be(kimGetsNews);

        await stranger.PostFormAsync("/Identity/Account/Manage/DeletePersonalData", new Dictionary<string, string> { ["password"] = StoreFactory.CustomerPassword });
        (await shop.QueryDbAsync(db => db.Users.AnyAsync(u => u.Email == Kim))).Should().BeFalse();
        (await shop.QueryDbAsync(db => db.PickupSubscribers.SingleAsync(s => s.Email == Kim))).IsSubscribed.Should().Be(kimGetsNews);
    }

    [Test]
    public async Task AStrangersAccountDoesNotGetThePrivatePickupMadeForTheAddress()
    {
        int bake = await shop.SeedProductAsync();
        HttpClient stranger = await RegisterAsync();
        HttpClient owner = await shop.CreateOwnerBrowserAsync();
        using HttpResponseMessage sent = await owner.PostFormAsync("/Owner/PrivatePickup", new Dictionary<string, string>
        {
            ["Input.Name"] = "Kim", ["Input.Email"] = Kim,
            ["Input.Words.Subject"] = "For you", ["Input.Words.Headline"] = "Hi", ["Input.Words.Body"] = "Hello", ["Input.Words.Ending"] = "Bye",
            ["QuoteInput.ApprovedPickupDate"] = "2099-01-01", ["QuoteInput.Location"] = "By the gate", ["QuoteInput.Instructions"] = "Ring twice",
            ["QuoteInput.Lines[0].ProductId"] = $"{bake}", ["QuoteInput.Lines[0].Quantity"] = "5", ["QuoteInput.Lines[0].UnitPrice"] = "4.00"
        });
        sent.StatusCode.Should().Be(HttpStatusCode.Redirect);
        CustomRequest request = await shop.QueryDbAsync(db => db.CustomRequests.SingleAsync());
        (await stranger.GetStringAsync("/Orders")).Should().NotContain(request.QuoteToken!);

        // Whoever has the email can open its link, which is what puts it in the account.
        await stranger.GetStringAsync($"/CustomOrder/{request.QuoteToken}");
        (await stranger.GetStringAsync("/Orders")).Should().Contain(request.QuoteToken!);
    }

    [Test]
    public async Task ANewPasswordByEmailConfirmsTheAddressToo()
    {
        await RegisterAsync();
        HttpClient browser = shop.CreateBrowser();
        await browser.PostFormAsync("/Identity/Account/ForgotPassword", new Dictionary<string, string> { ["Input.Email"] = Kim });
        string link = NewestLink("ResetPassword");
        string code = WebUtility.HtmlDecode(Regex.Match(await browser.GetStringAsync(link), "name=\"Input.Code\"[^>]*value=\"([^\"]*)\"").Groups[1].Value);
        await browser.PostFormAsync(link, new Dictionary<string, string>
        {
            ["Input.Code"] = code, ["Input.Email"] = Kim, ["Input.Password"] = "BrandNewPassword1!", ["Input.ConfirmPassword"] = "BrandNewPassword1!"
        });
        (await IsConfirmedAsync()).Should().BeTrue();
        (await GetsNewsAsync()).Should().BeTrue();
    }

    /// <summary>Customers from before this existed.</summary>
    [Test]
    public async Task NewsAnAccountAlreadyGotKeepsComingAndCanBeStopped()
    {
        HttpClient kim = await RegisterAsync();
        await shop.WithDbAsync(async db =>
        {
            string id = await db.Users.Where(u => u.Email == Kim).Select(u => u.Id).SingleAsync();
            await db.PickupReminderChoices.ExecuteDeleteAsync();
            db.PickupSubscribers.Add(new PickupSubscriber { Email = Kim, UserId = id, UnsubscribeToken = "t", IsSubscribed = true });
            await db.SaveChangesAsync();
        });

        await kim.PostFormAsync("/Identity/Account/Manage/Notifications", new Dictionary<string, string> { ["NotifyNewPickupDates"] = "true" });
        (await GetsNewsAsync()).Should().BeTrue();
        await kim.PostFormAsync("/Identity/Account/Manage/Notifications", new Dictionary<string, string> { ["NotifyNewPickupDates"] = "false" });
        (await GetsNewsAsync()).Should().BeFalse();
    }
}
