using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("CustomRequests")]
public class CustomRequestTests
{
    [Test]
    public async Task InvalidRequestIsRejectedAndNotSaved()
    {
        using var factory = new StoreFactory();

        using HttpResponseMessage response = await factory.CreateBrowser()
            .PostFormAsync(
                "/CustomRequest",
                new Dictionary<string, string>
                    { ["Input.Name"] = "Guest", ["Input.Email"] = "invalid", ["Input.Description"] = "Cake", });

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK, "the form is shown again with errors");
        (await factory.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task GuestCanSendARequestAndCannotForgeACustomerId()
    {
        using var factory = new StoreFactory();

        using HttpResponseMessage response = await factory.CreateBrowser()
            .PostFormAsync(
                "/CustomRequest",
                new Dictionary<string, string>
                {
                    ["Input.Name"] = "Guest", ["Input.Email"] = "guest@example.com", ["Input.Description"] = "<cake>",
                    ["Input.ApproximateDate"] = "2030-01-02", ["Input.CustomerId"] = "forged"
                });

        response.Location().Should().StartWith("/CustomRequestSent?conversation=");
        CustomRequest saved = await factory.QueryDbAsync(db => db.CustomRequests.SingleAsync());
        saved.CustomerId.Should().BeNull();
        saved.ApproximateDate.Should().Be(new DateOnly(2030, 1, 2));
    }

    [Test]
    public async Task SignedInCustomerRequestIsLinkedToTheirAccount()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync("customer@example.com");

        await client.PostFormAsync(
            "/CustomRequest",
            new Dictionary<string, string>
            {
                ["Input.Name"] = "Customer", ["Input.Email"] = "customer@example.com", ["Input.Description"] = "Rolls"
            });

        CustomRequest saved = await factory.QueryDbAsync(db => db.CustomRequests.SingleAsync());
        string customerId = await factory.QueryDbAsync(db =>
            db.Users.Where(u => u.Email == "customer@example.com").Select(u => u.Id).SingleAsync());
        saved.CustomerId.Should().Be(customerId);
    }
}
