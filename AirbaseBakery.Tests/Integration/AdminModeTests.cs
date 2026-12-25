using System.Net;
using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests.Integration;

public class AdminModeTests
{
    private const string EditorScript = "/js/inline-editor.";
    private const string AdminMenu = "aria-label=\"Owner tools\"";

    [TestCase("/", "/Owner")]
    [TestCase("/Catalog", "/Owner")]
    [TestCase("/About", "/Owner")]
    [TestCase("/Cart", "/Owner")]
    [TestCase("/Orders", "/Owner/Orders")]
    [TestCase("/Messages", "/Owner/Messages")]
    public async Task ShopPagesTakeTheOwnerToTheAdminVersion(string page, string admin)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetAsync(page)).Location().Should().Be(admin);
        (await owner.GetAsync(admin)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.CreateBrowser().GetAsync(page)).Headers.Location?.OriginalString.Should().NotStartWith("/Owner");
    }

    [TestCase("/Privacy")]
    [TestCase("/Identity/Account/Manage")]
    public async Task OtherPagesKeepTheAdminMenu(string page)
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync(page)).Should().Contain(AdminMenu).And.Contain("See the site as a customer")
            .And.NotContain("My orders").And.NotContain("data-cart-count");
    }

    [Test]
    public async Task EditingTheSiteLastsUntilTheOwnerOpensAnAdminTool()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        (await owner.GetAsync("/edit-site?page=/About")).Location().Should().Be("/About");
        foreach (string page in new[] { "/About", "/", "/Catalog" })
        {
            (await owner.GetStringAsync(page)).Should().Contain(EditorScript).And.NotContain(AdminMenu);
        }

        (await owner.GetAsync("/Cart")).Location().Should().Be("/Owner");
        await owner.GetStringAsync("/Owner/SiteContent");
        (await owner.GetAsync("/About")).Location().Should().Be("/Owner");
    }

    [Test]
    public async Task OnlyTheOwnerCanEditTheSite()
    {
        using var factory = new StoreFactory();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("customer@example.com", fullName: "Cam Customer");

        (await customer.GetAsync("/edit-site?page=/About")).StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await customer.GetStringAsync("/About")).Should().NotContain(EditorScript);
        (await (await factory.CreateOwnerBrowserAsync()).GetAsync("/edit-site?page=https://evil.example")).Location().Should().Be("/");
    }
}
