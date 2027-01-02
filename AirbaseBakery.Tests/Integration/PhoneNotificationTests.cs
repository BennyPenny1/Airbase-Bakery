using System.Net;
using System.Text.Json;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace AirbaseBakery.Tests.Integration;

/// <summary>The site on a phone's home screen, and the notifications it shows there.</summary>
public class PhoneNotificationTests
{
    private const string Mine = "/Identity/Account/Manage/Notifications";
    private const string Choices = "/Owner/Notifications";
    private const string Jane = "jane@example.com";

    private FakePhones phones = null!;
    private FakeEmail email = null!;
    private StoreFactory shop = null!;

    [SetUp]
    public void SetUp()
    {
        phones = new FakePhones();
        email = new FakeEmail();
        shop = new StoreFactory(new Dictionary<string, string?>(phones.Settings) { ["Email:Owner"] = "bakery@example.com" }, emailDelivery: email, phones: phones);
    }

    [TearDown]
    public void TearDown()
    {
        shop.Dispose();
        phones.Dispose();
    }

    [Test]
    public async Task AMessageReachesTheOwnersPhoneAndOpensTheConversation()
    {
        using HttpClient owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone phone = await phones.TurnOnAsync(owner, Choices);

        await WriteToTheBakeryAsync("Do you have\nany  nut-free rolls?");

        FakePhones.Shown shown = phone.Shown.Should().ContainSingle().Subject;
        shown.Title.Should().Be("Message from Jane");
        shown.Body.Should().Be("Do you have any nut-free rolls?");
        (await owner.GetAsync(shown.Url)).StatusCode.Should().Be(HttpStatusCode.OK, "tapping it opens that page");
        email.Sent.Should().ContainSingle(m => m.To == "bakery@example.com", "the email goes too");
    }

    [Test]
    public async Task CustomersAreAskedToGetAlertsUntilTheyDo()
    {
        string[] pages = ["/", "/Catalog", "/Contact"];
        using HttpClient visitor = shop.CreateBrowser();
        foreach (string page in pages)
        {
            (await visitor.GetStringAsync(page)).Should().Contain("/Identity/Account/Register?returnUrl=%2FIdentity%2FAccount%2FManage%2FNotifications")
                .And.NotContain("Turn on notifications").And.NotContain("you@example.com\"", "the site no longer asks for only an email");
        }

        using HttpClient jane = shop.CreateBrowser();
        await jane.RegisterAsync(Jane, StoreFactory.CustomerPassword);
        foreach (string page in pages)
        {
            (await jane.GetStringAsync(page)).Should().Contain("Turn on notifications").And.NotContain("Create an account");
        }

        await phones.TurnOnAsync(jane, Mine);
        foreach (string page in pages)
        {
            (await jane.GetStringAsync(page)).Should().NotContain("Turn on notifications").And.NotContain("#drop-alerts").And.NotContain("alerts below");
        }
    }

    [Test]
    public async Task TheOwnerChoosesWhatComesByEmailAndWhatComesByPhone()
    {
        using HttpClient owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone phone = await phones.TurnOnAsync(owner, Choices);

        await ChooseAsync(owner, email: "message", phone: "closed");
        await WriteToTheBakeryAsync("First");
        phone.Shown.Should().BeEmpty();
        email.Sent.Should().ContainSingle();

        await ChooseAsync(owner, email: "closed", phone: "message");
        await WriteToTheBakeryAsync("Second");
        phone.Shown.Should().ContainSingle();
        email.Sent.Should().ContainSingle("messages are no longer emailed");

        string page = await owner.GetStringAsync(Choices);
        page.Should().MatchRegex("name=\"Phone\" value=\"message\" checked").And.NotMatchRegex("name=\"Email\" value=\"message\" checked");
    }

    [Test]
    public async Task PaymentProblemsAreAlwaysEmailed()
    {
        using HttpClient owner = await shop.CreateOwnerBrowserAsync();
        await ChooseAsync(owner, email: "closed", phone: "closed");

        (await UseAsync<OrderNotifications, bool>(n => n.TellOwnerAsync(OwnerNotices.Payment, new OwnerNews("Refund failed", "Look at it.", "/Owner/Orders", "Open the order")))).Should().BeTrue();

        email.Sent.Should().ContainSingle(m => m.Subject == "Refund failed");
    }

    [Test]
    public async Task NormalOrdersOnlyRingWhenAskedFor()
    {
        using HttpClient owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone phone = await phones.TurnOnAsync(owner, Choices);
        int quiet = await AddOrderAsync("someone"), loud = await AddOrderAsync("someone");

        await UseAsync<OrderNotifications>(n => n.SendAsync(quiet));
        phone.Shown.Should().BeEmpty();
        email.Sent.Should().BeEmpty();

        await ChooseAsync(owner, email: "message", phone: "order");
        await UseAsync<OrderNotifications>(n => n.SendAsync(loud));
        await UseAsync<OrderNotifications>(n => n.SendAsync(loud));

        phone.Shown.Should().ContainSingle().Which.Body.Should().Be("6 × Classic roll. Pickup Thursday, January 1.");
        email.Sent.Should().BeEmpty();
        (await owner.GetStringAsync("/Owner/Orders")).Should().NotContain("own copy of this order didn", "nothing went wrong");
    }

    [Test]
    public async Task ACustomOrderThatCannotBeEmailedRingsOnce()
    {
        using HttpClient owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone phone = await phones.TurnOnAsync(owner, Choices);
        int id = await AddOrderAsync("someone", isCustom: true);
        email.Fail = true;

        await UseAsync<OrderNotifications>(n => n.SendAsync(id));
        await UseAsync<OrderNotifications>(n => n.SendAsync(id));

        phone.Shown.Should().ContainSingle().Which.Title.Should().Be($"Request paid: order #{id}");
    }

    [Test]
    public async Task ClosingADateSendsTheCountToThePhone()
    {
        using HttpClient owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone phone = await phones.TurnOnAsync(owner, Choices);
        await shop.SeedProductAsync();
        await AddOrderAsync("someone");
        int day = await shop.QueryDbAsync(db => db.PickupDays.Select(d => d.Id).SingleAsync());

        await UseAsync<OrderNotifications>(n => n.SendPickupCutoffSummaryAsync(day));
        await UseAsync<OrderNotifications>(n => n.SendPickupCutoffSummaryAsync(day));

        FakePhones.Shown shown = phone.Shown.Should().ContainSingle().Subject;
        shown.Title.Should().Be("Orders closed for Thursday, January 1");
        shown.Body.Should().Be("1 order, 6 items to bake.", "this order isn't tied to a bake, so it has no type");
        (await owner.GetAsync(shown.Url)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task ARefundIsShownOnThePhoneEvenWhenTheEmailFails()
    {
        using HttpClient jane = await CustomerAsync(Jane);
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine);
        int id = await AddOrderAsync(await IdOfAsync(Jane));
        email.Fail = true;

        (await UseAsync<OrderNotifications, bool>(n => n.SendRefundConfirmationAsync(id, 1250))).Should().BeFalse("the email didn't go out");

        hers.Shown.Should().ContainSingle().Which.Title.Should().Be("Your order is cancelled");
    }

    [Test]
    public async Task ACustomerHearsAboutTheirOwnOrderAndNobodyElses()
    {
        using HttpClient jane = await CustomerAsync(Jane), sam = await CustomerAsync("sam@example.com");
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine), theirs = await phones.TurnOnAsync(sam, Mine);
        int id = await AddOrderAsync(await IdOfAsync(Jane));

        await UseAsync<OrderNotifications>(n => n.SendPickupChangedAsync(StoreFactory.OpenPickupDate));
        await UseAsync<OrderNotifications>(n => n.SendRefundConfirmationAsync(id, 1250));

        hers.Shown.Select(s => s.Title).Should().Equal("Your pickup details changed", "Your order is cancelled");
        hers.Shown[1].Body.Should().Contain("$12.50");
        (await jane.GetAsync(hers.Shown[0].Url)).StatusCode.Should().Be(HttpStatusCode.OK);
        theirs.Shown.Should().BeEmpty();
    }

    [Test]
    public async Task AnAnswerFromTheBakeryReachesTheCustomersPhone()
    {
        using HttpClient jane = await CustomerAsync(Jane), owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone phone = await phones.TurnOnAsync(jane, Mine);
        await WriteToTheBakeryAsync("Hi", jane);
        int id = await shop.QueryDbAsync(db => db.Conversations.Select(c => c.Id).SingleAsync());

        await owner.PostFormAsync($"/Owner/Messages/{id}", new Dictionary<string, string> { ["Body"] = "Hello Jane!" });

        FakePhones.Shown shown = phone.Shown.Should().ContainSingle().Subject;
        shown.Body.Should().Be("Hello Jane!");
        (await jane.GetAsync(shown.Url)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task AnAnnouncementGoesToPhonesThatWantNewsEvenWithNobodyToEmail()
    {
        using HttpClient jane = await CustomerAsync(Jane), sam = await CustomerAsync("sam@example.com"), owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine), theirs = await phones.TurnOnAsync(sam, Mine), bakery = await phones.TurnOnAsync(owner, Choices);
        await sam.PostFormAsync(Mine, new Dictionary<string, string> { ["PhoneNews"] = "false" });

        CampaignSendResult result = await UseAsync<PickupBroadcastService, CampaignSendResult>(
            b => b.SendCampaignAsync(new EmailDraft("It is open", "New date!", new string('a', 400)), "https://shop.example.com"));

        FakePhones.Shown shown = hers.Shown.Should().ContainSingle().Subject;
        shown.Title.Should().Be("New date!");
        shown.Body.Should().HaveLength(180).And.EndWith("…");
        shown.Url.Should().Be("/Catalog");
        theirs.Shown.Should().BeEmpty();
        bakery.Shown.Should().BeEmpty("the owner sent it");
        result.Campaign.PhoneCount.Should().Be(1);
        (await owner.GetStringAsync("/Owner/Emails")).Should().Contain("1 on their phone").And.NotContain("No active subscribers");
    }

    [Test]
    public async Task TheDashboardCountsEveryoneWhoSignedUpOnce()
    {
        using HttpClient jane = await CustomerAsync(Jane), owner = await shop.CreateOwnerBrowserAsync();
        await phones.TurnOnAsync(jane, Mine);
        await shop.WithDbAsync(db => db.PickupSubscribers.ExecuteDeleteAsync());
        Task<int> CountAsync() => UseAsync<PhoneNotices, int>(p => p.CountSignedUpAsync());
        Task SignUpAsync(string address) => UseAsync<PickupBroadcastService, PickupSubscriber>(b => b.SubscribeAsync(address));

        (await CountAsync()).Should().Be(1, "she only gets it on her phone");
        await SignUpAsync(Jane);
        (await CountAsync()).Should().Be(1, "both ways is still one person");
        await SignUpAsync("sam@example.com");
        (await CountAsync()).Should().Be(2);
        (await owner.GetStringAsync("/Owner")).Should().Contain("Signed up for news and offers");
    }

    [Test]
    public async Task TakingSomeoneOffTheListStopsNewsOnTheirPhoneToo()
    {
        using HttpClient jane = await CustomerAsync(Jane), owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine);
        PickupSubscriber row = await UseAsync<PickupBroadcastService, PickupSubscriber>(b => b.SubscribeAsync(Jane));

        await owner.PostEmptyFormAsync("/Owner/Emails", $"/Owner/Emails?handler=RemoveSubscriber&id={row.Id}");

        (await UseAsync<PhoneNotices, int>(p => p.CountSignedUpAsync())).Should().Be(0);
        await UseAsync<PickupBroadcastService, CampaignSendResult>(b => b.SendCampaignAsync(new EmailDraft("New date!", "Hi", "Rolls"), "https://shop.example.com"));
        hers.Shown.Should().BeEmpty();
    }

    [Test]
    public async Task APromoThatOnlyReachedPhonesSaysSo()
    {
        using HttpClient jane = await CustomerAsync(Jane);
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine);
        await shop.WithDbAsync(db => db.PickupSubscribers.ExecuteDeleteAsync());
        var promo = new PromoCode { Code = "HELLO", PercentOff = 10, IsActive = true, EmailSubject = "Hi", EmailBody = "Hello" };
        await shop.WithDbAsync(async db => { db.PromoCodes.Add(promo); await db.SaveChangesAsync(); });

        (int sent, int failed, _, int onPhones) = await UseAsync<PromoMailing, (int, int, string?, int)>(m => m.SendAsync(promo, "https://shop.example.com"));

        (sent, failed, onPhones).Should().Be((0, 0, 1));
        hers.Shown.Should().ContainSingle();
    }

    [Test]
    public async Task ANewAccountGetsNewsBothWaysUnlessItSaysNo()
    {
        foreach (bool yes in new[] { true, false })
        {
            string who = yes ? "yes@example.com" : "no@example.com";
            using HttpClient customer = shop.CreateBrowser();
            await customer.PostFormAsync("/Identity/Account/Register", new Dictionary<string, string>
            {
                ["Input.FullName"] = "Lee", ["Input.Email"] = who, ["Input.Password"] = "Password123!", ["Input.ConfirmPassword"] = "Password123!", ["Input.NotifyNewPickupDates"] = yes ? "true" : "false"
            });
            await phones.TurnOnAsync(customer, Mine);

            string id = await IdOfAsync(who);
            (await shop.QueryDbAsync(db => db.PushDevices.Where(d => d.UserId == id).Select(d => d.WantsNews).SingleAsync())).Should().Be(yes);
            (await shop.QueryDbAsync(db => db.PickupSubscribers.Where(s => s.Email == who).Select(s => s.IsSubscribed).SingleAsync())).Should().Be(yes);
        }
    }

    [Test]
    public async Task RemindersComeTheWayTheyChose()
    {
        using HttpClient jane = await CustomerAsync(Jane);
        await AddOrderAsync(await IdOfAsync(Jane));
        string janeId = await IdOfAsync(Jane);
        int order = await shop.QueryDbAsync(db => db.Orders.Select(o => o.Id).SingleAsync());
        async Task ChooseAsync(bool byEmail, bool byPhone) => await jane.PostFormAsync(Mine, new Dictionary<string, string>
        {
            ["RemindByEmail"] = byEmail ? "true" : "false", ["RemindByPhone"] = byPhone ? "true" : "false"
        });
        async Task<bool> RemindAsync() => await UseAsync<PickupReminders, PickupReminderChoice>(r => r.ChoiceAsync(janeId)) is var choice &&
            await UseAsync<OrderNotifications, bool>(n => n.SendPickupReminderAsync(order, ReminderTime.Usual, "https://shop.example.com", choice));

        await ChooseAsync(false, false);
        (await jane.GetStringAsync("/Orders")).Should().Contain("Pickup reminders: off.");
        FakePhones.Phone phone = await phones.TurnOnAsync(jane, Mine);

        await ChooseAsync(false, true);
        email.Sent.Clear();
        (await RemindAsync()).Should().BeTrue();
        phone.Shown.Should().ContainSingle();
        email.Sent.Should().BeEmpty();

        await ChooseAsync(true, false);
        (await RemindAsync()).Should().BeTrue();
        phone.Shown.Should().ContainSingle("only email this time");
        email.Sent.Should().ContainSingle();

        await ChooseAsync(false, true);
        await shop.WithDbAsync(db => db.PushDevices.ExecuteDeleteAsync());
        (await RemindAsync()).Should().BeTrue();
        email.Sent.Should().HaveCount(2, "there is no phone left to reach");
    }

    [Test]
    public async Task AnAnnouncementCanStayOffPhones()
    {
        using HttpClient jane = await CustomerAsync(Jane), owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone phone = await phones.TurnOnAsync(jane, Mine);
        await UseAsync<PickupBroadcastService>(b => b.SubscribeAsync(Jane));

        await owner.PostFormAsync("/Owner/Emails", new Dictionary<string, string>
        {
            ["Compose.Audience"] = CampaignAudiences.Subscribers, ["Compose.Words.Subject"] = "Hi", ["Compose.Words.Body"] = "Hello", ["Compose.Words.AlsoPhones"] = "false"
        }, "/Owner/Emails?handler=SendCampaign");

        email.Sent.Should().ContainSingle();
        phone.Shown.Should().BeEmpty();
        (await shop.QueryDbAsync(db => db.EmailCampaigns.SingleAsync())).AlsoPhones.Should().BeFalse("what is kept says what happened");
    }

    [Test]
    public async Task NewsForOneDateReachesItsPaidCustomersWhateverTheyChose()
    {
        using HttpClient jane = await CustomerAsync(Jane), sam = await CustomerAsync("sam@example.com");
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine), theirs = await phones.TurnOnAsync(sam, Mine);
        await jane.PostFormAsync(Mine, new Dictionary<string, string> { ["PhoneNews"] = "false" });
        await shop.SeedProductAsync();
        await AddOrderAsync(await IdOfAsync(Jane));
        int day = await shop.QueryDbAsync(db => db.PickupDays.Select(d => d.Id).SingleAsync());

        await UseAsync<PickupBroadcastService, CampaignSendResult>(b => b.SendCampaignAsync(
            new EmailDraft("About Saturday", "Running late", "Ten minutes!", day, Audience: CampaignAudiences.PaidCustomers), "https://shop.example.com"));

        hers.Shown.Should().ContainSingle().Which.Title.Should().Be("Running late");
        theirs.Shown.Should().BeEmpty();
    }

    [Test]
    public async Task ThePhoneFollowsTheEmailUntilTheOwnerWritesHerOwnWords()
    {
        using HttpClient jane = await CustomerAsync(Jane), owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine);
        async Task SendAsync(string heading, string? title, string? text) => await UseAsync<PickupBroadcastService, CampaignSendResult>(
            b => b.SendCampaignAsync(new EmailDraft("Subject", heading, "Rolls on Saturday", PhoneTitle: title, PhoneText: text), "https://shop.example.com"));

        await SendAsync("First", null, " ");
        await SendAsync("Second", "Psst", null);
        await SendAsync("Third", null, "Come early");

        hers.Shown.Select(s => (s.Title, s.Body)).Should().Equal(("First", "Rolls on Saturday"), ("Psst", "Rolls on Saturday"), ("Third", "Come early"));
    }

    [Test]
    public async Task APromoThatReachedNobodyCanStillBeSent()
    {
        await shop.SeedProductAsync();
        using HttpClient jane = await CustomerAsync(Jane), owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine);
        await shop.WithDbAsync(db => db.PickupSubscribers.ExecuteDeleteAsync());
        var form = new Dictionary<string, string>
        {
            ["Input.Code"] = "ROLLS10", ["Input.DiscountType"] = "percent", ["Input.Value"] = "10", ["Input.SendEmail"] = "true", ["Input.Words.AlsoPhones"] = "false"
        };

        await owner.PostFormAsync("/Owner/Promos", form, "/Owner/Promos?handler=Create");
        hers.Shown.Should().BeEmpty();
        int id = await shop.QueryDbAsync(db => db.PromoCodes.Select(p => p.Id).SingleAsync());
        string edit = $"/Owner/Promos?edit={id}";
        (await owner.GetStringAsync(edit)).Should().Contain("promo-email-toggle");

        // As long as the box allows, and with a line break, which is posted as two characters.
        (form["Input.Words.AlsoPhones"], form["Input.Words.PhoneText"]) = ("true", new string('a', 100) + "\r\n" + new string('b', 79));
        await owner.PostFormAsync(edit, form, $"/Owner/Promos?handler=Create&edit={id}");
        hers.Shown.Should().ContainSingle();
        (await owner.GetStringAsync(edit)).Should().NotContain("promo-email-toggle", "it has gone out");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AMessageLeftOffPhonesIsOnlyEmailed(bool isPicked)
    {
        using HttpClient jane = await CustomerAsync(Jane);
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine);
        int id = await shop.QueryDbAsync(async db =>
        {
            var promo = new PromoCode { Code = "ROLL10", PercentOff = 10, AlsoPhones = false, IsRestrictedToRecipients = isPicked, EmailSubject = "Hi", EmailBody = "Hi", Recipients = isPicked ? [new PromoCodeRecipient { Email = Jane }] : [] };
            db.Add(promo);
            await db.SaveChangesAsync();
            return promo.Id;
        });
        email.Sent.Clear();

        await UseAsync<PromoMailing>(async m => await m.SendAsync(await shop.QueryDbAsync(db => db.PromoCodes.Include(p => p.Recipients).SingleAsync(p => p.Id == id)), "https://shop.example.com"));

        email.Sent.Should().Contain(m => m.To == Jane);
        hers.Shown.Should().BeEmpty();
        (await UseAsync<PhoneNotices, int>(p => p.CountSignedUpAsync(alsoPhones: false))).Should().Be(1);
    }

    [Test]
    public async Task APromosPhoneWordsArePreviewedAndSentAsWritten()
    {
        await shop.SeedProductAsync(); // so there is something to order, and it goes right away
        using HttpClient jane = await CustomerAsync(Jane), owner = await shop.CreateOwnerBrowserAsync();
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine);
        var form = new Dictionary<string, string> { ["Input.Code"] = "ROLLS10", ["Input.DiscountType"] = "percent", ["Input.SendEmail"] = "true" };
        Task<HttpResponseMessage> PreviewAsync() => owner.PostFormAsync("/Owner/Promos", form, "/Owner/Promos?handler=Preview");
        async Task<string?[]> WordsAsync()
        {
            using HttpResponseMessage answer = await PreviewAsync();
            JsonElement shown = JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement;
            return [.. new[] { "phoneTitle", "phoneBody", "usualTitle", "usualBody" }.Select(name => shown.GetProperty(name).GetString())];
        }

        (await PreviewAsync()).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, "it has no amount yet");
        form["Input.Value"] = "10";
        (await WordsAsync()).Should().Equal("A special offer for you", "10% off with code ROLLS10.", "A special offer for you", "10% off with code ROLLS10.");
        form["Input.Words.Headline"] = "{{Discount}} for you";
        (await WordsAsync()).Should().Equal("10% off for you", "10% off with code ROLLS10.", "10% off for you", "10% off with code ROLLS10.");
        (form["Input.Words.PhoneTitle"], form["Input.Words.PhoneText"]) = ("Treat yourself", "Type {{Code}} for {{Discount}}");
        (await WordsAsync()).Should().Equal("Treat yourself", "Type ROLLS10 for 10% off", "10% off for you", "10% off with code ROLLS10.");
        (await shop.QueryDbAsync(db => db.PromoCodes.AnyAsync())).Should().BeFalse("a preview saves nothing");

        await owner.PostFormAsync("/Owner/Promos", form, "/Owner/Promos?handler=Create");
        FakePhones.Shown got = hers.Shown.Should().ContainSingle().Subject;
        (got.Title, got.Body).Should().Be(("Treat yourself", "Type ROLLS10 for 10% off"));
        email.Sent.Should().Contain(m => m.To == Jane && m.Html!.Contains("10% off for you"));
    }

    [Test]
    public async Task APromoCodeIsShownOnPhonesOfThoseWhoWereEmailedIt()
    {
        using HttpClient jane = await CustomerAsync(Jane), sam = await CustomerAsync("sam@example.com");
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine), theirs = await phones.TurnOnAsync(sam, Mine);

        await UseAsync<OrderNotifications>(n => n.SendPromoEmailAsync(
            new PromoCode { Code = "ROLL10", PercentOff = 10, IsRestrictedToRecipients = true }, [new PromoEmailRecipient(Jane, "Jane")], "Hi {{Name}}", "Use {{Code}}", "https://shop.example.com"));

        hers.Shown.Should().ContainSingle().Which.Body.Should().Be("10% off with code ROLL10.");
        theirs.Shown.Should().BeEmpty();

        await sam.PostFormAsync(Mine, new Dictionary<string, string> { ["PhoneNews"] = "false" });
        foreach (bool picked in new[] { false, true })
        {
            await UseAsync<OrderNotifications>(n => n.SendPromoEmailAsync(
                new PromoCode { Code = "ROLL20", PercentOff = 20, IsRestrictedToRecipients = picked }, [new PromoEmailRecipient("sam@example.com", "Sam")], "Hi", "Use {{Code}}", "https://shop.example.com"));
            theirs.Shown.Should().HaveCount(picked ? 1 : 0, "one picked for them isn't news");
        }
    }

    [Test]
    public async Task APromoForEveryoneReachesThoseWhoChoseOnlyTheirPhoneOnce()
    {
        using HttpClient jane = await CustomerAsync(Jane), sam = await CustomerAsync("sam@example.com");
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine), theirs = await phones.TurnOnAsync(sam, Mine);
        await jane.PostFormAsync(Mine, new Dictionary<string, string> { ["NotifyNewPickupDates"] = "false", ["PhoneNews"] = "true" });
        await sam.PostFormAsync(Mine, new Dictionary<string, string> { ["NotifyNewPickupDates"] = "true", ["PhoneNews"] = "false" });
        email.Sent.Clear();
        var promo = new PromoCode { Code = "ROLL10", PercentOff = 10, IsActive = true, EmailSubject = "Hi", EmailBody = "Use {{Code}}" };
        await shop.WithDbAsync(async db =>
        {
            db.PromoCodes.Add(promo);
            await db.SaveChangesAsync();
        });

        for (int i = 0; i < 2; i++)
        {
            using IServiceScope scope = shop.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AirbaseBakery.Core.Data.StoreDbContext>();
            await scope.ServiceProvider.GetRequiredService<PromoMailing>().SendAsync(await db.PromoCodes.Include(p => p.Recipients).SingleAsync(), "https://shop.example.com");
        }

        hers.Shown.Should().ContainSingle();
        theirs.Shown.Should().BeEmpty();
        email.Sent.Should().Contain(m => m.To == "sam@example.com").And.NotContain(m => m.To == Jane);
    }

    [Test]
    public async Task SigningOutSilencesThePhone()
    {
        using HttpClient jane = await CustomerAsync(Jane);
        FakePhones.Phone phone = await phones.TurnOnAsync(jane, Mine);

        await jane.PostEmptyFormAsync("/Identity/Account/Logout", "/Identity/Account/Logout");
        await SendTestTo(Jane);

        phone.Shown.Should().BeEmpty();
        (await shop.QueryDbAsync(db => db.PushDevices.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task ANewPasswordSilencesOtherPhonesUntilTheySignInAgain()
    {
        using HttpClient jane = await CustomerAsync(Jane), lost = shop.CreateBrowser();
        await lost.SignInAsync(Jane, StoreFactory.CustomerPassword);
        FakePhones.Phone hers = await phones.TurnOnAsync(jane, Mine), stolen = await phones.TurnOnAsync(lost, Mine);

        (await jane.PostFormAsync("/Identity/Account/Manage/ChangePassword", new Dictionary<string, string>
        {
            ["Input.OldPassword"] = StoreFactory.CustomerPassword, ["Input.NewPassword"] = "Different456!", ["Input.ConfirmPassword"] = "Different456!"
        })).StatusCode.Should().Be(HttpStatusCode.Redirect);
        await phones.TurnOnAsync(jane, Mine, hers); // app.js does this by itself on the next page
        await SendTestTo(Jane);

        hers.Shown.Should().ContainSingle();
        stolen.Shown.Should().BeEmpty();
    }

    [Test]
    public async Task APhoneBelongsToWhoeverIsSignedInOnIt()
    {
        using HttpClient jane = await CustomerAsync(Jane), sam = await CustomerAsync("sam@example.com");
        FakePhones.Phone shared = await phones.TurnOnAsync(jane, Mine);
        await phones.TurnOnAsync(sam, Mine, shared);

        await SendTestTo(Jane);
        shared.Shown.Should().BeEmpty();
        await SendTestTo("sam@example.com");
        shared.Shown.Should().ContainSingle();
    }

    [Test]
    public async Task APhoneWithoutTheAppAnyMoreIsForgottenAndTheOthersStillRing()
    {
        using HttpClient jane = await CustomerAsync(Jane), other = shop.CreateBrowser();
        await other.SignInAsync(Jane, StoreFactory.CustomerPassword);
        FakePhones.Phone gone = await phones.TurnOnAsync(jane, Mine), kept = await phones.TurnOnAsync(other, Mine);
        gone.IsGone = true;

        await SendTestTo(Jane);

        kept.Shown.Should().ContainSingle();
        (await shop.QueryDbAsync(db => db.PushDevices.CountAsync())).Should().Be(1);
    }

    [Test]
    public async Task OtherDevicesCanBeRemovedButOnlyYourOwn()
    {
        using HttpClient jane = await CustomerAsync(Jane), sam = await CustomerAsync("sam@example.com");
        await phones.TurnOnAsync(jane, Mine);
        int id = await shop.QueryDbAsync(db => db.PushDevices.Select(d => d.Id).SingleAsync());

        await sam.PostEmptyFormAsync(Mine, $"/push/remove/{id}");
        (await shop.QueryDbAsync(db => db.PushDevices.CountAsync())).Should().Be(1);
        (await jane.PostEmptyFormAsync(Mine, $"/push/remove/{id}?returnUrl={Mine}")).Location().Should().Be(Mine);
        (await shop.QueryDbAsync(db => db.PushDevices.CountAsync())).Should().Be(0);
    }

    [TestCase("https://evil.example.com/x")]
    [TestCase("https://fcm.googleapis.com.evil.example.com/x")]
    [TestCase("https://evilpush.apple.com/x")]
    [TestCase("http://web.push.apple.com/x")]
    [TestCase("https://web.push.apple.com:8443/x")]
    [TestCase("https://a@web.push.apple.com/x")]
    [TestCase("https://169.254.169.254/metadata")]
    [TestCase("")]
    public async Task OnlyRealNotificationServicesAreAccepted(string address)
    {
        using HttpClient jane = await CustomerAsync(Jane);

        (await FakePhones.PostAsync(jane, Mine, "/push/on", new FakePhones.Phone(address).SignUp)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await FakePhones.PostAsync(jane, Mine, "/push/on", new { endpoint = "https://web.push.apple.com/x", publicKey = "nope", secret = "nope" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task StrangersAndForgedRequestsAreRefused()
    {
        using HttpClient visitor = shop.CreateBrowser(), jane = await CustomerAsync(Jane);
        object signUp = phones.AddPhone().SignUp;

        (await visitor.PostAsync("/push/on", System.Net.Http.Json.JsonContent.Create(signUp))).IsSuccessStatusCode.Should().BeFalse();
        (await jane.PostAsync("/push/on", System.Net.Http.Json.JsonContent.Create(signUp))).StatusCode.Should().Be(HttpStatusCode.BadRequest, "it has no form token");
        (await visitor.GetStringAsync("/")).Should().NotContain("push-key");
    }

    [Test]
    public async Task DeletingAnAccountForgetsItsPhonesAndTheCopyListsThem()
    {
        using HttpClient jane = await CustomerAsync(Jane);
        FakePhones.Phone phone = await phones.TurnOnAsync(jane, Mine);
        var user = await shop.QueryDbAsync(db => db.Users.SingleAsync(u => u.Email == Jane));

        (await UseAsync<AccountData, AccountData.Copy>(a => a.CopyAsync(user))).Notifications.Should().ContainSingle();
        using (IServiceScope scope = shop.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Microsoft.AspNetCore.Identity.IdentityUser>>();
            (await scope.ServiceProvider.GetRequiredService<AccountData>().DeleteAsync((await users.FindByIdAsync(user.Id))!)).Succeeded.Should().BeTrue();
        }

        (await shop.QueryDbAsync(db => db.PushDevices.CountAsync())).Should().Be(0);
        phone.Shown.Should().BeEmpty();
    }

    [Test]
    public async Task WithoutKeysEverythingElseStillWorks()
    {
        using var plain = new StoreFactory();
        using HttpClient owner = await plain.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync(Choices)).Should().Contain("Phone notifications aren't set up yet").And.NotContain("push-key");
        await ChooseAsync(owner, email: "message", phone: "");
        (await plain.QueryDbAsync(db => db.StoreSettings.Select(s => s.OwnerPhoneNotices).FirstAsync())).Should().BeNull("the phone boxes were switched off");
        (await owner.GetStringAsync("/Owner/Emails")).Should().NotContain("phones with the app");
    }

    [Test]
    public async Task TheAppCanBeAddedWithAnIconForEveryPhone()
    {
        using HttpClient visitor = shop.CreateBrowser();
        (await visitor.GetStringAsync("/")).Should().Contain("rel=\"manifest\"").And.Contain("rel=\"apple-touch-icon\"");

        using JsonDocument details = JsonDocument.Parse(await visitor.GetStringAsync("/site.webmanifest"));
        details.RootElement.GetProperty("display").GetString().Should().Be("standalone");
        var icons = details.RootElement.GetProperty("icons").EnumerateArray().ToList();
        icons.Select(i => i.GetProperty("purpose").GetString()).Should().Equal("any", "any", "maskable", "maskable");
        foreach (JsonElement icon in icons)
        {
            using SKBitmap picture = SKBitmap.Decode(await visitor.GetByteArrayAsync(icon.GetProperty("src").GetString()));
            $"{picture.Width}x{picture.Height}".Should().Be(icon.GetProperty("sizes").GetString());
            picture.GetPixel(0, 0).Alpha.Should().Be(255, "phones turn see-through corners black");
        }

        using SKBitmap badge = SKBitmap.Decode(await visitor.GetByteArrayAsync("/brand/badge.png"));
        badge.GetPixel(0, 0).Alpha.Should().Be(0, "Android only uses its shape");
    }

    [Test]
    public async Task OnlyAccountsAreOfferedTheAppAndOneAnswerIsEnough()
    {
        const string bar = "id=\"app-bar\"", link = "data-add-to-phone-spot";
        using HttpClient visitor = shop.CreateBrowser();
        (await visitor.GetStringAsync("/")).Should().NotContain(bar).And.Contain(link, "anyone can still find it in the menu");

        using HttpClient jane = await CustomerAsync(Jane);
        using HttpClient sam = await CustomerAsync("sam@example.com");
        using HttpClient owner = await shop.CreateOwnerBrowserAsync();
        (await jane.GetStringAsync("/")).Should().Contain(bar);
        (await jane.GetStringAsync("/Catalog")).Should().NotContain(bar);
        (await owner.GetStringAsync("/Owner")).Should().Contain(bar);

        (await jane.PostAsync("/phone-offer/close", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "other sites can't answer for her");
        for (int i = 0; i < 2; i++)
        {
            (await FakePhones.PostAsync(jane, "/", "/phone-offer/close", new { })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using HttpClient otherPhone = shop.CreateBrowser();
        await otherPhone.SignInAsync(Jane, StoreFactory.CustomerPassword);
        foreach (HttpClient browser in new[] { jane, otherPhone })
        {
            foreach (string page in new[] { "/", "/Orders" })
            {
                (await browser.GetStringAsync(page)).Should().NotContain(bar).And.Contain(link);
            }
        }

        (await sam.GetStringAsync("/")).Should().Contain(bar, "it is one account's answer");
    }

    [Test]
    public async Task TheAppsOwnFilesWorkWhileTheShopIsClosed()
    {
        using var closed = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true", ["Maintenance:OwnerAccessCode"] = "a-long-access-code", ["Maintenance:BackDate"] = "2099-01-01T00:00:00Z" });
        using HttpClient visitor = closed.CreateBrowser();

        foreach (string path in new[] { "/sw.js", "/site.webmanifest", "/Offline", "/brand/badge.png" })
        {
            (await visitor.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.OK, path);
        }

        (await visitor.GetAsync("/sw.js")).Headers.CacheControl!.ToString().Should().Contain("no-cache", "a phone must not hang on to an old one");
    }

    private async Task<HttpClient> CustomerAsync(string address)
    {
        HttpClient browser = shop.CreateBrowser();
        await browser.RegisterAsync(address);
        return browser;
    }

    private async Task WriteToTheBakeryAsync(string words, HttpClient? from = null)
    {
        using HttpClient visitor = shop.CreateBrowser();
        (await (from ?? visitor).PostFormAsync("/Contact", new Dictionary<string, string>
        {
            ["Input.Name"] = "Jane", ["Input.Email"] = Jane, ["Input.Topic"] = "General question", ["Input.Message"] = words
        }, "/Contact?handler=SendMessage")).StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    private static async Task ChooseAsync(HttpClient owner, string email, string phone) =>
        (await owner.PostFormAsync(Choices, new Dictionary<string, string> { ["Email"] = email, ["Phone"] = phone })).StatusCode.Should().Be(HttpStatusCode.Redirect);

    private Task<string> IdOfAsync(string address) => shop.QueryDbAsync(db => db.Users.Where(u => u.Email == address).Select(u => u.Id).SingleAsync());

    private async Task SendTestTo(string address)
    {
        string id = await IdOfAsync(address);
        await UseAsync<PhoneNotices, int>(p => p.ToCustomerAsync(id, new PhoneNotice("Test", "Test", "/")));
    }

    private Task<int> AddOrderAsync(string customerId, bool isCustom = false) => shop.QueryDbAsync(async db =>
    {
        var order = new Order
        {
            CustomerId = customerId, PickupDate = StoreFactory.OpenPickupDate, PaymentStatus = PaymentStatuses.Paid, IsCustomOrder = isCustom, CreatedAt = DateTimeOffset.UtcNow,
            Items = [new OrderItem { ProductName = "Classic roll", Quantity = 6, UnitPriceCents = 500 }]
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    });

    private async Task UseAsync<T>(Func<T, Task> use) where T : notnull
    {
        using IServiceScope scope = shop.Services.CreateScope();
        await use(scope.ServiceProvider.GetRequiredService<T>());
    }

    private async Task<TResult> UseAsync<T, TResult>(Func<T, Task<TResult>> use) where T : notnull
    {
        using IServiceScope scope = shop.Services.CreateScope();
        return await use(scope.ServiceProvider.GetRequiredService<T>());
    }
}
