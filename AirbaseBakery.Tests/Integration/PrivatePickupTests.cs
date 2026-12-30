using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

/// <summary>A private pickup the owner makes for someone who didn't ask starts at waiting for payment, by her own rules.</summary>
[Category("Integration")]
[Category("Owner")]
public class PrivatePickupTests
{
    private const string PageUrl = "/Owner/PrivatePickup";
    private const string Customer = "regular@example.com";

    private static async Task<int> SeedStrictBakeAsync(StoreFactory app)
    {
        int id = await app.SeedProductAsync("Maple Roll", 500, isAvailable: false);
        await app.WithDbAsync(async db =>
        {
            Product bake = await db.Products.SingleAsync();
            (bake.MinimumQuantity, bake.PrivateMinimumQuantity, bake.PrivateQuantityStep) = (6, 12, 4);
            await db.SaveChangesAsync();
        });
        return id;
    }

    private static Dictionary<string, string> Form(int bake, string email = Customer) => new()
    {
        ["Input.Name"] = "Riley", ["Input.Email"] = email,
        ["Input.Words.Subject"] = "Something for you", ["Input.Words.Headline"] = "Because you're a regular", ["Input.Words.Body"] = "I baked these with you in mind.", ["Input.Words.Ending"] = "Can't wait to see you.",
        ["QuoteInput.ApprovedPickupDate"] = "2099-01-01", ["QuoteInput.Location"] = "By the gate", ["QuoteInput.Instructions"] = "Ring twice",
        ["QuoteInput.Lines[0].ProductId"] = $"{bake}", ["QuoteInput.Lines[0].Quantity"] = "5", ["QuoteInput.Lines[0].UnitPrice"] = "4.00"
    };

    [Test]
    public async Task ItIsApprovedAndWaitingForPaymentInTheirAccountWithNoneOfTheRequestRules()
    {
        var email = new FakeEmail();
        using var app = new StoreFactory(emailDelivery: email);
        int bake = await SeedStrictBakeAsync(app); // archived, 12 at least, in fours
        using HttpClient customer = await app.CreateCustomerBrowserAsync(Customer);
        using HttpClient owner = await app.CreateOwnerBrowserAsync();

        using HttpResponseMessage sent = await owner.PostFormAsync(PageUrl, Form(bake, "Regular@Example.com"));

        sent.Headers.Location!.ToString().Should().Contain("tab=quoted").And.EndWith("#request-1");
        CustomRequest request = await app.QueryDbAsync(db => db.CustomRequests.Include(r => r.Order!.Items).SingleAsync());
        request.Should().Match<CustomRequest>(r => r.MadeByOwner && r.Status == CustomRequestStatuses.Quoted && r.RequestType == CustomRequestTypes.CustomDate && r.CustomerId != null);
        request.Order!.Should().Match<Order>(o => o.PaymentStatus == PaymentStatuses.Pending && o.TotalCents == 2000 && o.CustomRequestId == request.Id && o.CustomerId == request.CustomerId);
        request.Order!.Items.Should().ContainSingle().Which.Quantity.Should().Be(5);

        EmailMessage mail = email.Sent.Should().ContainSingle(m => m.Subject == "Something for you").Subject;
        mail.Html.Should().Contain("I baked these with you in mind.").And.Contain("By the gate").And.Contain($"/CustomOrder/{request.QuoteToken}").And.NotContain("request has been approved");
        WebUtility.HtmlDecode(mail.Html).Should().Contain("Can't wait to see you.").And.NotContain("I start on your order");

        (await customer.GetStringAsync("/Orders")).Should().Contain($"/CustomOrder/{request.QuoteToken}");
        (await customer.GetStringAsync($"/CustomOrder/{request.QuoteToken}")).Should().Contain("Your private pickup is approved, Riley!").And.NotContain("Your request");
        (await owner.GetStringAsync("/Owner/CustomRequests?tab=quoted")).Should().Contain("You made this").And.Contain("Maple Roll").And.NotContain("Requested date")
            .And.Contain("Copy payment link").And.NotContain("Email it again").And.NotContain("Change the price");
    }

    [Test]
    public async Task SendingItTwiceMakesOne()
    {
        var email = new FakeEmail();
        using var app = new StoreFactory(emailDelivery: email);
        int bake = await SeedStrictBakeAsync(app);
        using HttpClient owner = await app.CreateOwnerBrowserAsync();
        string key = Regex.Match(await owner.GetStringAsync(PageUrl), "name=\"Key\"[^>]*value=\"([0-9a-f]{48})\"").Groups[1].Value;
        key.Should().NotBeEmpty();

        for (int click = 0; click < 2; click++)
        {
            Dictionary<string, string> form = Form(bake);
            form["Key"] = key;
            (await owner.PostFormAsync(PageUrl, form)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        }

        (await app.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(1);
        (await app.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(1);
        email.Sent.Should().ContainSingle(m => m.To == Customer);
    }

    [Test]
    public async Task ANewPriceForAClosedOneOpensItsOwnFormWithEverythingStillThere()
    {
        var email = new FakeEmail();
        using var app = new StoreFactory(emailDelivery: email);
        int bake = await SeedStrictBakeAsync(app);
        using HttpClient owner = await app.CreateOwnerBrowserAsync();
        await owner.PostFormAsync(PageUrl, Form(bake));
        string oldLink = (await app.QueryDbAsync(db => db.CustomRequests.SingleAsync())).QuoteToken!;

        Task<HttpResponseMessage> NewPriceAsync() => owner.PostFormAsync(
            "/Owner/CustomRequests?tab=closed", new Dictionary<string, string> { ["requestId"] = "1" }, "/Owner/CustomRequests?handler=ChangePrice");
        await NewPriceAsync();
        (await app.QueryDbAsync(db => db.CustomRequests.SingleAsync())).Should().Match<CustomRequest>(
            r => r.Status == CustomRequestStatuses.Quoted && r.QuoteToken == oldLink, "one that waits for payment can't change");
        await app.CreateBrowser().PostEmptyFormAsync($"/CustomOrder/{oldLink}", $"/CustomOrder/{oldLink}?handler=DeclineQuote");

        using HttpResponseMessage change = await NewPriceAsync();
        change.Headers.Location!.ToString().Should().Contain("/Owner/PrivatePickup?id=1");
        (await owner.GetStringAsync($"{PageUrl}?id=1")).Should().Contain("value=\"Riley\"").And.Contain("Because you&#x27;re a regular").And.Contain("Can&#x27;t wait to see you.").And.Contain("By the gate").And.Contain("value=\"4.00\"");
        (await owner.GetStringAsync("/Owner/CustomRequests?tab=new")).Should().Contain("Not sent").And.Contain("Finish and send");

        Dictionary<string, string> again = Form(bake);
        (again["Id"], again["QuoteInput.Lines[0].UnitPrice"]) = ("1", "3.00");
        await owner.PostFormAsync($"{PageUrl}?id=1", again);

        CustomRequest request = await app.QueryDbAsync(db => db.CustomRequests.Include(r => r.Order!.Items).SingleAsync());
        request.Status.Should().Be(CustomRequestStatuses.Quoted);
        request.Order!.TotalCents.Should().Be(1500);
        request.QuoteToken.Should().NotBe(oldLink, "the old price must not be payable");
        (await app.QueryDbAsync(db => db.Orders.CountAsync(o => o.PaymentStatus == PaymentStatuses.Pending))).Should().Be(1);
    }

    [Test]
    public async Task ThePreviewShowsHerWordsAndSavesNothing()
    {
        using var app = new StoreFactory();
        int bake = await SeedStrictBakeAsync(app);
        using HttpClient owner = await app.CreateOwnerBrowserAsync();

        string shown = await (await owner.PostFormAsync(PageUrl, Form(bake), PageUrl + "?handler=Preview")).Content.ReadAsStringAsync();

        shown.Should().Contain("I baked these with you in mind.").And.Contain("Ring twice").And.Contain("\"phoneTitle\":\"Because you");
        (await owner.PostFormAsync(PageUrl, [], PageUrl + "?handler=Preview")).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await app.QueryDbAsync(db => db.CustomRequests.AnyAsync())).Should().BeFalse();
    }

    [Test]
    public async Task WithoutANameAnEmailOrAPlaceNothingIsSent()
    {
        var email = new FakeEmail();
        using var app = new StoreFactory(emailDelivery: email);
        int bake = await SeedStrictBakeAsync(app);
        using HttpClient owner = await app.CreateOwnerBrowserAsync();
        Dictionary<string, string> form = Form(bake, "");
        (form["Input.Name"], form["QuoteInput.Location"], form["QuoteInput.ApprovedPickupDate"]) = ("", "", "2099-02-02"); // not one of her pickup dates

        string page = await (await owner.PostFormAsync(PageUrl, form)).Content.ReadAsStringAsync();

        page.Should().Contain("Enter their name.").And.Contain("Enter their email.").And.Contain("so say where they pick up");
        (await app.QueryDbAsync(db => db.CustomRequests.AnyAsync())).Should().BeFalse();
        email.Sent.Should().BeEmpty();
    }

    [Test]
    public async Task ApprovingARequestDoesNotFollowTheRulesForAskingEither()
    {
        using var app = new StoreFactory(emailDelivery: new FakeEmail());
        int bake = await SeedStrictBakeAsync(app);
        await app.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(new CustomRequest { Name = "Gail", Email = "gail@example.com", Description = "Twelve?", RequestType = CustomRequestTypes.CustomDate });
            await db.SaveChangesAsync();
        });
        using HttpClient owner = await app.CreateOwnerBrowserAsync();
        Dictionary<string, string> form = Form(bake);
        form["QuoteInput.RequestId"] = "1";

        await owner.PostFormAsync("/Owner/CustomRequests?reviewId=1", form, "/Owner/CustomRequests?handler=ApproveQuote");

        (await app.QueryDbAsync(db => db.Orders.Include(o => o.Items).SingleAsync())).Items.Single().Quantity.Should().Be(5, "12 at least in fours is only for asking");
    }
}
