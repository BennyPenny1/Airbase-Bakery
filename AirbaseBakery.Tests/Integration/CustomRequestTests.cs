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

    [Test]
    public async Task ChangingAPriceStartsFromTheOldOne()
    {
        using var factory = new StoreFactory();
        int roll = await factory.SeedProductAsync("Classic Roll", 500);
        int id = 0;
        await factory.WithDbAsync(async db =>
        {
            var request = new CustomRequest
            {
                Name = "Dana", Email = "dana@example.com", Description = "Party tray", Status = CustomRequestStatuses.Quoted, QuoteToken = "tok",
                ApprovedPickupDate = new DateOnly(2099, 3, 4), ApprovedPickupWindow = "2:00 PM – 3:30 PM", ApprovedPickupLocation = "Chapel car park",
                ApprovedPickupInstructions = "By the bench", OwnerResponse = "Happy to bake these", ServiceFeeCents = 700,
                Order = new Order
                {
                    CustomerId = "guest:dana@example.com", PickupDate = new DateOnly(2099, 3, 4), IsCustomOrder = true, PaymentStatus = PaymentStatuses.Pending,
                    Items = [new OrderItem { ProductId = roll, ProductName = "Classic Roll", Quantity = 37, UnitPriceCents = 415 }, new OrderItem { ProductName = "Service fee", Quantity = 1, UnitPriceCents = 700, IsFee = true }]
                }
            };
            db.CustomRequests.Add(request);
            await db.SaveChangesAsync();
            request.Order!.CustomRequestId = id = request.Id;
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage changed = await owner.PostFormAsync(
            "/Owner/CustomRequests?tab=quoted", new Dictionary<string, string> { ["requestId"] = id.ToString() }, "/Owner/CustomRequests?handler=ChangePrice");
        string form = await owner.GetStringAsync(changed.Location()!);

        form.Should().Contain("value=\"37\"").And.Contain("value=\"4.15\"").And.Contain("Chapel car park").And.Contain("By the bench")
            .And.Contain("Happy to bake these").And.Contain("value=\"7.00\"").And.Contain("value=\"2099-03-04\"")
            .And.MatchRegex("value=\"14:00\"[^>]*selected");
    }
}
