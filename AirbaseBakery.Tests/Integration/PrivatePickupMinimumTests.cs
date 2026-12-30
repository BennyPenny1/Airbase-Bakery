using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AirbaseBakery.UI.Pages;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>How many of each bake someone can ask for, on a private pickup and for the next pickup date.</summary>
public class PrivatePickupMinimumTests
{
    private const string Form = "/CustomRequest?reason=date";

    [TestCase("Requested flavors:\n- 8 x Classic\n- 4 x custom bake (see notes)\n\nNotes:\nA wreath\n\nNotes:\nnone", "A wreath\n\nNotes:\nnone", "4")]
    [TestCase("Requested flavors:\r\n- 8 x Classic\r\n\r\nNotes:\r\nThanks", "Thanks", null)]
    [TestCase("Requested flavors:\n- 8 x Classic", "", null)]
    [TestCase("Requested bakes:\n- 8 x Classic\n- 4 x custom bake (see notes)\n\nNotes:\nA wreath", "A wreath", "4")]
    [TestCase("Something lemony", "Something lemony", null)]
    public void TheOwnerSeesTheCustomersOwnWords(string description, string note, string? customBakes) =>
        RequestWords.Split(description).Should().Be((note, customBakes));

    [Test]
    public async Task ABakeCanHaveItsOwnAmountsForPrivatePickups()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        int tray = await factory.SeedProductAsync("Tray roll", 300, minimumQuantity: 4, quantityStep: 2);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        Dictionary<string, string> form = new()
        {
            ["Input.Id"] = $"{tray}", ["Input.Name"] = "Tray roll", ["Input.Price"] = "3.00", ["Input.MinimumQuantity"] = "4", ["Input.QuantityStep"] = "2",
            ["Input.PrivateMinimumQuantity"] = "8", ["Input.PrivateQuantityStep"] = "4"
        };
        await owner.PostFormAsync($"/Owner/ProductEdit?id={tray}", form);
        (await factory.QueryDbAsync(db => db.Products.Select(p => new { p.PrivateMinimumQuantity, p.PrivateQuantityStep }).SingleAsync()))
            .Should().Be(new { PrivateMinimumQuantity = (int?)8, PrivateQuantityStep = (int?)4 });
        (await owner.GetStringAsync("/Owner/ProductEdit?handler=PrivateAmounts&Input.MinimumQuantity=4&Input.QuantityStep=2&Input.PrivateMinimumQuantity=8&Input.PrivateQuantityStep=4"))
            .Should().Be("Customers can order 8, 12, 16 and so on.");

        string page = WebUtility.HtmlDecode(await (await factory.CreateCustomerBrowserAsync()).GetStringAsync(Form));
        page.Should().Contain("sets of 4 · minimum 8").And.Contain("data-smallest=\"8\"").And.Contain("sets of 2 · minimum 4");

        using HttpResponseMessage four = await AskAsync(factory, CustomRequestTypes.CustomDate, tray, 4, "");
        WebUtility.HtmlDecode(await four.Content.ReadAsStringAsync()).Should().Contain("The smallest order of Tray roll is 8, so 4 doesn't work.");
        (await AskAsync(factory, CustomRequestTypes.CustomDate, tray, 12, "")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await AskAsync(factory, CustomRequestTypes.CatalogRequest, tray, 4, "")).StatusCode.Should().Be(HttpStatusCode.Redirect, "a bake request is for a normal pickup date");
        (await (await factory.CreateBrowser().GetAsync("/Catalog")).Content.ReadAsStringAsync()).Should().Contain("data-step=\"2\"").And.NotContain("minimum 8", "the shop keeps the usual amounts");

        form["Input.PrivateMinimumQuantity"] = form["Input.PrivateQuantityStep"] = "";
        await owner.PostFormAsync($"/Owner/ProductEdit?id={tray}", form);
        (await AskAsync(factory, CustomRequestTypes.CustomDate, tray, 4, "")).StatusCode.Should().Be(HttpStatusCode.Redirect, "blank is the usual amounts");
    }

    [TestCase(CustomRequestTypes.CustomDate)]
    [TestCase(CustomRequestTypes.CatalogRequest)]
    public async Task BakesPickedOnARequestFollowTheirSets(string type)
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        int pairs = await factory.SeedProductAsync("Twin roll", 300, minimumQuantity: 2, quantityStep: 2);
        (await (await factory.CreateCustomerBrowserAsync()).GetStringAsync(Form)).Should().Contain("sets of 2").And.Contain("max=\"500\"").And.Contain("data-step=\"2\"");

        using HttpResponseMessage three = await AskAsync(factory, type, pairs, 3, "");
        WebUtility.HtmlDecode(await three.Content.ReadAsStringAsync()).Should().Contain("Twin roll is sold in sets of 2, so 3 doesn't work.");
        (await SentAsync()).Should().Be(0);

        using HttpResponseMessage four = await AskAsync(factory, type, pairs, 4, "");
        four.StatusCode.Should().Be(HttpStatusCode.Redirect);
        using HttpResponseMessage note = await AskAsync(factory, type, pairs, 0, "Just 3 twin rolls, please");
        note.StatusCode.Should().Be(HttpStatusCode.Redirect, "an odd amount can be asked for in words");
        (await SentAsync()).Should().Be(2);

        Task<int> SentAsync() => factory.QueryDbAsync(async db => await db.CustomRequests.CountAsync() + await db.NextOrderRequests.CountAsync());
    }

    [Test]
    public async Task EveryRequestFollowsEachBakesSmallestOrder()
    {
        var mail = new FakeEmail();
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Email:Owner"] = "bakery@example.com" }, emailDelivery: mail);
        int tray = await factory.SeedProductAsync("Tray roll", 300, minimumQuantity: 4, quantityStep: 2);
        (await (await factory.CreateCustomerBrowserAsync()).GetStringAsync(Form)).Should().Contain("minimum 4").And.Contain("data-smallest=\"4\"");

        using HttpResponseMessage two = await AskAsync(factory, CustomRequestTypes.CustomDate, tray, 2, "");
        WebUtility.HtmlDecode(await two.Content.ReadAsStringAsync()).Should().Contain("The smallest order of Tray roll is 4, so 2 doesn't work.");
        (await factory.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(0);

        (await AskAsync(factory, CustomRequestTypes.CustomDate, tray, 4, "")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        mail.Sent.Single(m => m.Subject.StartsWith("New private pickup request")).PlainText.Should().Contain("- 4 x Tray roll: $12.00\nTotal at menu prices: $12.00");
        (await AskAsync(factory, CustomRequestTypes.CustomDate, tray, 0, "Could I have just 2 tray rolls?")).StatusCode.Should().Be(HttpStatusCode.Redirect, "fewer can be asked for in words");
        (await AskAsync(factory, CustomRequestTypes.CatalogRequest, tray, 2, "")).StatusCode.Should().Be(HttpStatusCode.OK, "a bake request follows the same rule");
    }

    private static async Task<HttpResponseMessage> AskAsync(StoreFactory factory, string type, int product, int rolls, string idea) =>
        await (await factory.CreateCustomerBrowserAsync()).PostFormAsync(Form, new Dictionary<string, string>
        {
            ["Input.RequestType"] = type, ["Input.Name"] = "Morgan", ["Input.Email"] = "morgan@example.com",
            ["Input.ApproximateDate"] = "2099-02-03", ["Input.Description"] = idea,
            ["Input.RequestedItems[0].ProductId"] = product.ToString(), ["Input.RequestedItems[0].Quantity"] = rolls.ToString()
        }, Form);
}
