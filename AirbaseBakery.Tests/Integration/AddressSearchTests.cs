using System.Net;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace AirbaseBakery.Tests.Integration;

public class AddressSearchTests
{
    private const string Answer = """
        {"features":[
          {"properties":{"type":"Address","address":{"formattedAddress":"12 Elm Road, Testham, IP1 1AA, England, United Kingdom"}}},
          {"properties":{"type":"Park","name":"Test Park","address":{"formattedAddress":"Testham, United Kingdom"}}},
          {"properties":{"type":"Address","address":{}}}]}
        """;

    [Test]
    public async Task SuggestsAddressesInTheStoresCountryWithoutPuttingTheKeyInTheUrl()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var maps = new FakeMaps(HttpStatusCode.OK, Answer);

        IReadOnlyList<string> found = await Search(scope, maps).FindAsync(" 12 Elm & co ");

        found.Should().Equal("12 Elm Road, Testham, IP1 1AA", "Test Park, Testham");
        maps.Asked!.RequestUri!.AbsoluteUri.Should().Contain("query=12%20Elm%20%26%20co").And.Contain("countryRegion=GB").And.Contain("coordinates=", "Azure Maps refuses a search without them")
            .And.NotContain("test-key");
        maps.Asked.Headers.GetValues("subscription-key").Should().Equal("test-key");
    }

    [Test]
    public async Task ShortTextIsNotSent()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var maps = new FakeMaps(HttpStatusCode.OK, Answer);

        (await Search(scope, maps).FindAsync("12")).Should().BeEmpty();

        maps.Asked.Should().BeNull();
    }

    [Test]
    public async Task OnlyTheOwnerCanSearch()
    {
        await using var app = new StoreFactory();
        using HttpClient visitor = app.CreateBrowser();
        using HttpClient owner = await app.CreateOwnerBrowserAsync();

        (await visitor.GetAsync("/owner/addresses?q=12+Elm")).StatusCode.Should().NotBe(HttpStatusCode.OK);
        (await owner.GetStringAsync("/owner/addresses?q=12+Elm")).Should().Be("[]", "there is no key here");
    }

    [TestCase("12 Elm Road, Testham, IP1 1AA", true)]
    [TestCase("1 Main St, Dover, DE 19901, United States", true)]
    [TestCase("St. Edmund / near main gate", false)]
    [TestCase("Base housing, 12 Elm Road", false)]
    [TestCase("Base", false)]
    [TestCase(null, false)]
    public void OnlyAFullAddressGetsAMapLink(string? place, bool linked) =>
        (PickupPlace.MapUrl(place) is not null).Should().Be(linked);

    private static AddressSearch Search(IServiceScope scope, FakeMaps maps) =>
        new(maps, MsOptions.Create(new MapsOptions { Key = "test-key" }), scope.ServiceProvider.GetRequiredService<StoreConfigReader>());

    private sealed class FakeMaps(HttpStatusCode status, string body) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpRequestMessage? Asked { get; private set; }

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked = request;
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
            });
        }
    }
}
