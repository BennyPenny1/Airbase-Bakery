using System.Net;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.Core.Email;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Writing the words of an email: the same boxes on every page, and one page for the emails that go out by themselves.</summary>
public class EmailWordsTests
{
    private const string Inbox = "bakery@example.com";
    private const string Received = "/Owner/EmailWords/request-received";

    private static StoreFactory Create(FakeEmail email) => new(new Dictionary<string, string?> { ["Email:Owner"] = Inbox }, emailDelivery: email);

    [Test]
    public async Task HerWordsAreInTheSampleAndInTheRealEmailUntilSheClearsThem()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/Owner/Emails")).Should().Contain($"href=\"{Received}\"").And.NotContain("/Owner/EmailWords/password-reset");
        WebUtility.HtmlDecode(await owner.GetStringAsync(Received)).Should().Contain("placeholder=\"Request received\"").And.Contain("placeholder=\"Thank you!\"").And
            .Contain("placeholder=\"Optional\"").And.NotContain("Input.Subject").And.NotContain("data-also-phones");

        using HttpResponseMessage saved = await owner.PostFormAsync(Received, Words("Got it!", "Yay, thank you\r\nso much", "Talk soon <3"));
        saved.Location().Should().EndWith("/Owner/Emails#samples");
        (await owner.GetStringAsync(Received)).Should().Contain("value=\"Got it!\"").And.Contain("Talk soon &lt;3</textarea>");

        await SampleAsync();
        HttpClient customer = await factory.CreateCustomerBrowserAsync();
        await customer.PostFormAsync("/CustomRequest?reason=date", new Dictionary<string, string>
        {
            ["Input.RequestType"] = CustomRequestTypes.CustomDate, ["Input.Name"] = "Morgan", ["Input.Email"] = "morgan@example.com",
            ["Input.ApproximateDate"] = "2099-02-03", ["Input.Description"] = "A wreath"
        });
        foreach (string to in new[] { Inbox, "morgan@example.com" })
        {
            email.Sent.Single(m => m.To == to && m.Subject.EndsWith("I got your request")).Html.Should().Contain(">Got it!</h1>").And.Contain("Yay, thank you<br/>so much").And
                .Contain("Talk soon &lt;3").And.Contain("Nothing is booked or charged yet.");
        }

        // The usual words typed out again are the usual words, so they can still be improved.
        await owner.PostFormAsync(Received, Words(" ", "Thank you!", ""));
        (await factory.QueryDbAsync(db => db.EmailWords.SingleAsync())).Should().BeEquivalentTo(new EmailWords { EmailKey = "request-received" });
        email.Sent.Clear();
        await SampleAsync();
        email.Sent.Single().Html.Should().Contain(">Request received</h1>").And.Contain(">Thank you!</p>");

        Task SampleAsync() => owner.PostFormAsync("/Owner/Emails", new Dictionary<string, string> { ["key"] = "request-received" }, "/Owner/Emails?handler=SendSample");
    }

    [Test]
    public async Task ThePreviewShowsUnsavedWordsAndAPartThatDoesNotExistIsRefused()
    {
        using StoreFactory factory = Create(new FakeEmail());
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage preview = await owner.PostFormAsync(Received, Words("Hooray", "", ""), $"{Received}?handler=Preview");
        (await preview.Content.ReadAsStringAsync()).Should().Contain("Hooray").And.Contain("Thank you!");

        using HttpResponseMessage wrong = await owner.PostFormAsync("/Owner/EmailWords/refund", Words("Hi {{Name}}", "", ""));
        WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()).Should().Contain("{{Name}} can't be filled in here.");
        (await factory.QueryDbAsync(db => db.EmailWords.AnyAsync())).Should().BeFalse();
        (await owner.GetAsync("/Owner/EmailWords/password-reset")).StatusCode.Should().Be(HttpStatusCode.NotFound, "account emails aren't hers to change");
        (await (await factory.CreateCustomerBrowserAsync()).GetAsync(Received)).StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [TestCase("/Owner/Emails", "Compose.Words")]
    [TestCase("/Owner/PickupDateWizard?date=2099-05-01", "Input.Words")]
    [TestCase("/Owner/PrivatePickup", "Input.Words")]
    [TestCase("/Owner/Promos", "Input.Words")]
    [TestCase("/Owner/Season?key=christmas", "Input.Words")]
    public async Task EveryPageThatWritesAnEmailHasTheSameBoxes(string page, string prefix)
    {
        using StoreFactory factory = Create(new FakeEmail());
        await factory.SeedProductAsync();
        string html = WebUtility.HtmlDecode(await (await factory.CreateOwnerBrowserAsync()).GetStringAsync(page));

        int from = 0;
        foreach ((string box, string label, int most) in new[] { ("Subject", "Subject", 200), ("Headline", "Big heading", 200), ("Body", "Message", 4000), ("Ending", "Message at the bottom", 1000) })
        {
            int at = html.IndexOf($"name=\"{prefix}.{box}\"", from, StringComparison.Ordinal);
            at.Should().BeGreaterThan(from, "{0} comes next", box);
            html[from..at].Should().Contain($">{label}</label>");
            html[html.LastIndexOf('<', at)..html.IndexOf('>', at)].Should().Contain($"maxlength=\"{most}\"");
            from = at;
        }

        html.Should().Contain("data-preview-box");
    }

    [Test]
    public async Task AMessageAtTheBottomGoesOutUnderTheButtonAndIsKept()
    {
        var email = new FakeEmail();
        using StoreFactory factory = Create(email);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await factory.WithDbAsync(async db =>
        {
            db.PickupSubscribers.Add(new PickupSubscriber { Email = "fan@example.com", IsSubscribed = true, UnsubscribeToken = "t" });
            await db.SaveChangesAsync();
        });

        await owner.PostFormAsync("/Owner/Emails", new Dictionary<string, string>
        {
            ["Compose.Audience"] = CampaignAudiences.Subscribers, ["Compose.Words.Subject"] = "Hi", ["Compose.Words.Body"] = "Hello", ["Compose.Words.Ending"] = "P.S. Bring a friend"
        }, "/Owner/Emails?handler=SendCampaign");

        EmailMessage sent = email.Sent.Single(m => m.To == "fan@example.com");
        sent.Html!.IndexOf("P.S. Bring a friend", StringComparison.Ordinal).Should().BeGreaterThan(sent.Html.IndexOf("Reserve yours", StringComparison.Ordinal)).And
            .BeLessThan(sent.Html.IndexOf("Unsubscribe", StringComparison.Ordinal));
        sent.PlainText.Should().Contain("P.S. Bring a friend");
        (await factory.QueryDbAsync(db => db.EmailCampaigns.SingleAsync())).Ending.Should().Be("P.S. Bring a friend");

        email.Sent.Clear();
        await owner.PostFormAsync("/Owner/Promos", new Dictionary<string, string>
        {
            ["Input.Code"] = "ROLLS", ["Input.DiscountType"] = "percent", ["Input.Value"] = "10", ["Input.Words.Ending"] = "{{Code}} is my favorite"
        }, "/Owner/Promos?handler=SendTest");
        email.Sent.Single().Html.Should().Contain("ROLLS is my favorite</p>");

        await owner.PostFormAsync("/Owner/Season?key=christmas", new Dictionary<string, string> { ["Input.Words.Ending"] = "Stay warm" }, "/Owner/Season?key=christmas&handler=Save");
        (await factory.QueryDbAsync(db => db.SeasonMessages.SingleAsync())).Ending.Should().Be("Stay warm");
    }

    private static Dictionary<string, string> Words(string headline, string body, string ending) => new()
    {
        ["Input.Headline"] = headline, ["Input.Body"] = body, ["Input.Ending"] = ending
    };
}
