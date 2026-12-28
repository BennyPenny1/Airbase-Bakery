using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.UI.Pages;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>The smallest order the owner takes for a pickup date outside the schedule.</summary>
public class PrivatePickupMinimumTests
{
    private const string Form = "/CustomRequest?reason=date";

    [Test]
    public async Task OwnerSetsAndClearsTheSmallestOrder()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        await SetAsync(owner, "12");
        (await SavedAsync(factory)).Should().Be(12);
        (await owner.GetStringAsync("/Owner/Calendar")).Should().MatchRegex("name=\"PrivateMinimum\"[^>]*value=\"12\"|value=\"12\"[^>]*name=\"PrivateMinimum\"");
        (await factory.CreateBrowser().GetStringAsync(Form)).Should().Contain("Smallest order: 12 bakes");

        (await (await SetAsync(owner, "501")).Content.ReadAsStringAsync()).Should().Contain("from 1 to 500");
        (await SavedAsync(factory)).Should().Be(12);

        await SetAsync(owner, "");
        (await SavedAsync(factory)).Should().BeNull();
        (await factory.CreateBrowser().GetStringAsync(Form)).Should().NotContain("Smallest order");
    }

    [TestCase("Requested flavors:\n- 8 x Classic\n- 4 x custom bake (see notes)\n\nNotes:\nA wreath\n\nNotes:\nnone", "A wreath\n\nNotes:\nnone", "4")]
    [TestCase("Requested flavors:\r\n- 8 x Classic\r\n\r\nNotes:\r\nThanks", "Thanks", null)]
    [TestCase("Requested flavors:\n- 8 x Classic", "", null)]
    [TestCase("Requested bakes:\n- 8 x Classic\n- 4 x custom bake (see notes)\n\nNotes:\nA wreath", "A wreath", "4")]
    [TestCase("Something lemony", "Something lemony", null)]
    public void TheOwnerSeesTheCustomersOwnWords(string description, string note, string? customBakes) =>
        CustomRequestModel.WrittenPart(description).Should().Be((note, customBakes));

    [Test]
    public async Task PausingOrdersLeavesTheSmallestOrderAlone()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await SetAsync(owner, "12");

        await owner.PostFormAsync("/Owner/Calendar", new Dictionary<string, string> { ["OrdersPaused"] = "true" }, "/Owner/Calendar?handler=Pause");

        (await SavedAsync(factory)).Should().Be(12);
        (await factory.QueryDbAsync(db => db.StoreSettings.Select(s => s.OrdersPaused).SingleAsync())).Should().BeTrue();
    }

    [TestCase(11, null, "", "You have 11")]
    [TestCase(0, null, "A braided wreath", "You have 0. If you")]
    [TestCase(4, 7, "A braided wreath", "You have 11")]
    [TestCase(4, 8, "", "Describe the custom bake")]
    [TestCase(12, null, "", null)]
    [TestCase(4, 8, "A braided wreath", null)]
    [TestCase(0, 12, "A braided wreath", null)]
    public async Task AskingForAPrivateDateNeedsTheSmallestOrder(int rolls, int? custom, string idea, string? problem)
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        int roll = await factory.SeedProductAsync();
        await SetAsync(await factory.CreateOwnerBrowserAsync(), "12");

        using HttpResponseMessage answer = await AskAsync(factory, CustomRequestTypes.CustomDate, roll, rolls, custom, idea);

        List<string> saved = await factory.QueryDbAsync(db => db.CustomRequests.Select(r => r.Description).ToListAsync());
        if (problem is null)
        {
            answer.StatusCode.Should().Be(HttpStatusCode.Redirect);
            string request = saved.Should().ContainSingle().Subject;
            if (custom is not null)
            {
                request.Should().Contain($"- {custom} x custom bake");
            }
        }
        else
        {
            WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync()).Should().Contain(problem);
            saved.Should().BeEmpty();
        }
    }

    [Test]
    public async Task AskingForTheNextOrderHasNoSmallestOrder()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        int roll = await factory.SeedProductAsync();
        await SetAsync(await factory.CreateOwnerBrowserAsync(), "12");

        using HttpResponseMessage answer = await AskAsync(factory, CustomRequestTypes.CatalogRequest, roll, 1, null, "");

        answer.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.NextOrderRequests.CountAsync())).Should().Be(1);
    }

    [TestCase(CustomRequestTypes.CustomDate)]
    [TestCase(CustomRequestTypes.CatalogRequest)]
    public async Task BakesPickedOnARequestFollowTheirSets(string type)
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        int pairs = await factory.SeedProductAsync("Twin roll", 300, minimumQuantity: 2, quantityStep: 2);
        (await (await factory.CreateCustomerBrowserAsync()).GetStringAsync(Form)).Should().Contain("sets of 2").And.MatchRegex("max=\"500\"\\s+step=\"2\"");

        using HttpResponseMessage three = await AskAsync(factory, type, pairs, 3, null, "");
        WebUtility.HtmlDecode(await three.Content.ReadAsStringAsync()).Should().Contain("Twin roll is sold in sets of 2, so 3 doesn't work.");
        (await SentAsync()).Should().Be(0);

        using HttpResponseMessage four = await AskAsync(factory, type, pairs, 4, null, "");
        four.StatusCode.Should().Be(HttpStatusCode.Redirect);
        using HttpResponseMessage note = await AskAsync(factory, type, pairs, 0, null, "Just 3 twin rolls, please");
        note.StatusCode.Should().Be(HttpStatusCode.Redirect, "an odd amount can be asked for in words");
        (await SentAsync()).Should().Be(2);

        Task<int> SentAsync() => factory.QueryDbAsync(async db => await db.CustomRequests.CountAsync() + await db.NextOrderRequests.CountAsync());
    }

    [Test]
    public async Task APrivateDateFollowsEachBakesSmallestOrder()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        int tray = await factory.SeedProductAsync("Tray roll", 300, minimumQuantity: 4, quantityStep: 2);
        (await (await factory.CreateCustomerBrowserAsync()).GetStringAsync(Form)).Should().Contain("smallest order 4").And.Contain("data-smallest=\"4\"");

        using HttpResponseMessage two = await AskAsync(factory, CustomRequestTypes.CustomDate, tray, 2, null, "");
        WebUtility.HtmlDecode(await two.Content.ReadAsStringAsync()).Should().Contain("The smallest order of Tray roll is 4, so 2 doesn't work.");
        (await factory.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(0);

        (await AskAsync(factory, CustomRequestTypes.CustomDate, tray, 4, null, "")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await AskAsync(factory, CustomRequestTypes.CustomDate, tray, 0, null, "Could I have just 2 tray rolls?")).StatusCode.Should().Be(HttpStatusCode.Redirect, "fewer can be asked for in words");
        (await AskAsync(factory, CustomRequestTypes.CatalogRequest, tray, 2, null, "")).StatusCode.Should().Be(HttpStatusCode.Redirect, "a next order request only counts what people want");
    }

    private static Task<HttpResponseMessage> SetAsync(HttpClient owner, string minimum) =>
        owner.PostFormAsync("/Owner/Calendar", new Dictionary<string, string> { ["PrivateMinimum"] = minimum }, "/Owner/Calendar?handler=PrivateMinimum");

    private static Task<int?> SavedAsync(StoreFactory factory) =>
        factory.QueryDbAsync(db => db.StoreSettings.Select(s => s.PrivatePickupMinimum).SingleAsync());

    private static async Task<HttpResponseMessage> AskAsync(StoreFactory factory, string type, int product, int rolls, int? custom, string idea) =>
        await (await factory.CreateCustomerBrowserAsync()).PostFormAsync(Form, new Dictionary<string, string>
        {
            ["Input.RequestType"] = type, ["Input.Name"] = "Morgan", ["Input.Email"] = "morgan@example.com",
            ["Input.ApproximateDate"] = "2099-02-03", ["Input.Description"] = idea, ["Input.CustomQuantity"] = custom?.ToString() ?? "",
            ["Input.RequestedItems[0].ProductId"] = product.ToString(), ["Input.RequestedItems[0].Quantity"] = rolls.ToString()
        }, Form);
}
