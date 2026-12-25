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

        (await owner.GetAsync("/Owner")).StatusCode.Should().NotBe(HttpStatusCode.OK);

        (await owner.PostFormAsync("/About", [], Stop)).Location().Should().Be("/");
        (await owner.GetAsync("/")).Location().Should().Be("/Owner");
        (await owner.GetAsync("/Owner")).StatusCode.Should().Be(HttpStatusCode.OK);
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
