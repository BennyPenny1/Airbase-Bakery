using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.UI.Infrastructure;

[TestFixture]
[Category("Unit")]
public class BakeryListingTests
{
    [Test]
    public void TypedTextCannotEndTheScriptBlock()
    {
        const string hostile = "</script><script>alert(1)</script>";
        var store = new ResolvedStoreConfig(
            "Europe/London", hostile, hostile, null, null, null, false, DateTime.UnixEpoch, "", "", "", "",
            [new ResolvedContactChannel(1, ContactChannelTypes.Social, null, "x", null, "https://example.com/" + hostile, 0)]);

        string json = BakeryListing.Json(store, "https://bakery.example", hostile, null);

        json.Should().NotContain("<").And.NotContain(">").And.Contain("\"@type\":\"Bakery\"");
    }
}
