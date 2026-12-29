using System.Net;
using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Owner")]
public class OwnerAccessTests
{
    private static readonly string[] OwnerPages =
    [
        "/Owner/Labels?date=2099-01-01",
        "/Owner", "/Owner/Orders", "/Owner/Products", "/Owner/ProductEdit", "/Owner/Calendar",
        "/Owner/Financials", "/Owner/SiteContent", "/Owner/Theme", "/Owner/Seasons", "/Owner/Season?key=christmas",
        "/Owner/Settings", "/Owner/Planner", "/Owner/Kitchen?bake=1", "/Owner/Cookbook", "/Owner/RecipeCleanup", "/Owner/IngredientPrices", "/Owner/RecipePart", "/Owner/BakeRecipe/1", "/Owner/AiSetup", "/Owner/CustomRequests", "/Owner/PrivatePickup",
        "/Owner/PickupDates", "/Owner/PickupDateWizard", "/Owner/Emails", "/Owner/Notifications", "/Owner/VerifyOrder"
    ];

    [Test]
    public async Task VisitorsAreSentToSignInFromEveryOwnerPage()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();

        foreach (string page in OwnerPages)
        {
            (await client.GetAsync(page)).Location().Should().Contain("/Identity/Account/Login", page);
            (await client.PostAsync(page, new FormUrlEncodedContent([]))).StatusCode.Should()
                .BeOneOf(HttpStatusCode.Redirect, HttpStatusCode.BadRequest);
        }
    }

    [Test]
    public async Task CustomersAreDeniedEveryOwnerPageAndHandler()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync("customer@example.com");

        foreach (string page in OwnerPages)
        {
            (await client.GetAsync(page)).Location().Should().Contain("AccessDenied", page);
        }

        HttpResponseMessage deniedPost = await client.PostFormAsync(
            "/Catalog",
            new Dictionary<string, string> { ["OrdersPaused"] = "true", },
            "/Owner/Calendar?handler=Pause");
        deniedPost.Location().Should().Contain("AccessDenied");
    }

    [Test]
    public async Task SeededOwnerCanOpenEveryOwnerPage()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateOwnerBrowserAsync();

        // There is no bake yet whose recipe could be opened.
        foreach (string page in OwnerPages.Where(p => !p.StartsWith("/Owner/BakeRecipe") && !p.Contains("bake=1")))
        {
            (await client.GetAsync(page)).StatusCode.Should().Be(HttpStatusCode.OK, page);
        }

        (await client.GetStringAsync("/Owner")).Should().Contain("Getting started");
    }
}
