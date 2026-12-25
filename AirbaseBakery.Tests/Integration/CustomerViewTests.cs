using System.Net;
using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests.Integration;

public class CustomerViewTests
{
    private const string Start = "/customer-view/start";
    private const string Stop = "/customer-view/stop";
    private const string SwitchBack = "Back to admin";

    [Test]
    public async Task OwnerSeesTheSiteAsACustomerUntilTheySwitchBack()
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true" });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetAsync("/")).Location().Should().Be("/Owner");

        (await owner.PostFormAsync("/Owner", [], Start)).Location().Should().Be("/");

        (await owner.GetStringAsync("/About")).Should()
            .Contain(SwitchBack)
            .And.NotContain("/js/inline-editor.")
            .And.NotContain("Owner tools");
        foreach (string page in new[] { "/", "/Catalog", "/Cart", "/Orders" })
        {
            (await owner.GetAsync(page)).StatusCode.Should().Be(HttpStatusCode.OK, "a customer can open {0}", page);
        }

        (await owner.PostFormAsync("/About", [], Stop)).Location().Should().Be("/");
        (await owner.GetAsync("/")).Location().Should().Be("/Owner");
        (await owner.GetAsync("/Owner")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestCase("/Owner")]
    [TestCase("/Owner/Orders")]
    [TestCase("/edit-site?page=/About")]
    public async Task OpeningAnAdminAddressAlsoSwitchesBack(string address)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync("/Owner", [], Start);
        (await owner.GetStringAsync("/About")).Should().Contain(SwitchBack);

        (await owner.GetAsync(address)).Headers.Location?.OriginalString.Should().Be("/About");

        (await owner.GetAsync("/Orders")).Location().Should().Be("/Owner/Orders");
    }

    [Test]
    public async Task AnAdminPageRefreshingInAnotherTabDoesNotEndTheVisit()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync("/Owner", [], Start);

        using var refresh = new HttpRequestMessage(HttpMethod.Get, "/Owner/Orders");
        refresh.Headers.Add("HX-Request", "true");
        (await owner.SendAsync(refresh)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await owner.GetStringAsync("/About")).Should().Contain(SwitchBack);
    }

    [TestCase("/no-such-page")]
    [TestCase("/Privacy")]
    [TestCase("/Identity/Account/Manage")]
    [TestCase("/CustomRequest")]
    [TestCase("/Messages")]
    public async Task EveryCustomerPageHasTheWayBack(string page)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync("/Owner", [], Start);

        (await (await owner.GetAsync(page)).Content.ReadAsStringAsync()).Should().Contain(SwitchBack).And.Contain("Viewing as a customer");
    }

    [Test]
    public async Task TheOwnerSwitchesBetweenLookingAndEditingOnTheSamePage()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        await owner.PostFormAsync("/Owner", [], Start);
        (await owner.GetStringAsync("/About")).Should().Contain("Edit this page").And.NotContain("data-inline-field");

        (await owner.GetAsync("/edit-site?page=%2FAbout")).Location().Should().Be("/About");
        (await owner.GetStringAsync("/About")).Should().Contain("Stop editing").And.Contain("data-inline-field").And.Contain(SwitchBack);

        (await owner.PostFormAsync("/About", new() { ["page"] = "/About" }, Start)).Location().Should().Be("/About");
        (await owner.GetStringAsync("/About")).Should().Contain("Viewing as a customer").And.NotContain("data-inline-field");
        (await owner.PostFormAsync("/About", new() { ["page"] = "https://example.com" }, Start)).Location().Should().Be("/");
    }

    [Test]
    public async Task SwitchingBackNeverMakesACustomerAnAdmin()
    {
        using var factory = new StoreFactory();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("customer@example.com", fullName: "Cam Customer");

        (await customer.PostFormAsync("/About", [], Start)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await customer.PostFormAsync("/About", [], Stop))
            .Location().Should().Be("/");

        (await customer.GetStringAsync("/About")).Should().NotContain(SwitchBack).And.NotContain("Owner tools");
        (await customer.GetAsync("/Owner")).StatusCode.Should().NotBe(HttpStatusCode.OK);
    }
}
