using System.Net;
using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests.Integration;

public class CustomerViewTests
{
    private const string Start = "/customer-view/start";
    private const string Stop = "/customer-view/stop";
    private const string SwitchBack = "Become admin again";

    [Test]
    public async Task OwnerSeesTheSiteAsACustomerUntilTheySwitchBack()
    {
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Maintenance:Enabled"] = "true" });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await owner.GetStringAsync("/")).Should().Contain("/js/inline-editor.").And.NotContain(SwitchBack);

        (await owner.PostFormAsync("/Owner", [], Start)).Location().Should().Be("/");

        (await owner.GetStringAsync("/About")).Should()
            .Contain(SwitchBack)
            .And.NotContain("/js/inline-editor.")
            .And.NotContain("Owner tools");
        (await owner.GetAsync("/Owner")).StatusCode.Should().NotBe(HttpStatusCode.OK);

        (await owner.PostFormAsync("/About", new Dictionary<string, string> { ["returnUrl"] = "/About" }, Stop))
            .Location().Should().Be("/About");

        (await owner.GetStringAsync("/About")).Should().Contain("/js/inline-editor.").And.NotContain(SwitchBack);
        (await owner.GetAsync("/Owner")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Test]
    public async Task SwitchingBackNeverMakesACustomerAnAdmin()
    {
        using var factory = new StoreFactory();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("customer@example.com", fullName: "Cam Customer");

        (await customer.PostFormAsync("/About", [], Start)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await customer.PostFormAsync("/About", new Dictionary<string, string> { ["returnUrl"] = "https://evil.example" }, Stop))
            .Location().Should().Be("/");

        (await customer.GetStringAsync("/About")).Should().NotContain(SwitchBack).And.NotContain("Owner tools");
        (await customer.GetAsync("/Owner")).StatusCode.Should().NotBe(HttpStatusCode.OK);
    }
}
