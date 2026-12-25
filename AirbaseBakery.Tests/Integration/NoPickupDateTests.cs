using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests;

[Category("Integration")]
public class NoPickupDateTests
{
    [TestCase("/")]
    [TestCase("/Catalog")]
    public async Task OnlyTheOwnerIsOfferedToAddAPickupDate(string page)
    {
        using var factory = new StoreFactory();
        const string button = "Add a pickup date</span>";

        (await (await factory.CreateOwnerBrowserAsync()).GetStringAsync(page)).Should().Contain(button);
        (await factory.CreateBrowser().GetStringAsync(page)).Should().NotContain(button);
    }
}
