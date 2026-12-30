using System.Net;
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

        using HttpResponseMessage response = await (await factory.CreateCustomerBrowserAsync())
            .PostFormAsync(
                "/CustomRequest",
                new Dictionary<string, string>
                    { ["Input.Name"] = "Guest", ["Input.Email"] = "invalid", ["Input.Description"] = "Cake", });

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.OK, "the form is shown again with errors");
        (await factory.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task GuestsSeeTheOptionsButNeedAnAccountToSend()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Classic Roll", 500);
        HttpClient guest = factory.CreateBrowser();

        (await guest.GetStringAsync("/CustomRequest?reason=date")).Should().Contain("Private pickup").And.Contain("Classic Roll")
            .And.Contain("Sign in to send a request").And.Contain("Create an account").And.Contain("returnUrl=%2FCustomRequest%3Freason%3Ddate")
            .And.NotContain("Input.Description").And.NotContain("req-submit-label");

        foreach (string type in new[] { CustomRequestTypes.CustomDate, CustomRequestTypes.CatalogRequest, CustomRequestTypes.CustomBake })
        {
            using HttpResponseMessage response = await guest.PostFormAsync("/CustomRequest", new Dictionary<string, string>
            {
                ["Input.RequestType"] = type, ["Input.Name"] = "Guest", ["Input.Email"] = "guest@example.com",
                ["Input.Description"] = "Cake", ["Input.ApproximateDate"] = "2099-01-02"
            });
            response.Location().Should().StartWith("/Identity/Account/Login?returnUrl=%2FCustomRequest");
        }

        (await factory.QueryDbAsync(async db => await db.CustomRequests.CountAsync() + await db.NextOrderRequests.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task ACustomerCannotForgeACustomerId()
    {
        using var factory = new StoreFactory();

        using HttpResponseMessage response = await (await factory.CreateCustomerBrowserAsync())
            .PostFormAsync(
                "/CustomRequest",
                new Dictionary<string, string>
                {
                    ["Input.Name"] = "Guest", ["Input.Email"] = "guest@example.com", ["Input.Description"] = "<cake>",
                    ["Input.ApproximateDate"] = "2030-01-02", ["Input.CustomerId"] = "forged"
                });

        response.Location().Should().StartWith("/CustomRequestSent?conversation=");
        CustomRequest saved = await factory.QueryDbAsync(db => db.CustomRequests.SingleAsync());
        saved.CustomerId.Should().NotBeNullOrEmpty().And.NotBe("forged");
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
    public async Task ANewPriceForAClosedRequestStartsFromTheOldOne()
    {
        using var factory = new StoreFactory();
        int roll = await factory.SeedProductAsync("Classic Roll", 500);
        int id = 0;
        await factory.WithDbAsync(async db =>
        {
            var request = new CustomRequest
            {
                Name = "Dana", Email = "dana@example.com", Description = "Party tray", Status = CustomRequestStatuses.Expired, QuoteToken = "tok",
                ApprovedPickupDate = new DateOnly(2099, 3, 4), ApprovedPickupWindow = "2:00 PM – 3:30 PM", ApprovedPickupLocation = "Chapel car park",
                ApprovedPickupInstructions = "By the bench", OwnerResponse = "Happy to bake these", ServiceFeeCents = 700,
                Order = new Order
                {
                    CustomerId = "guest:dana@example.com", PickupDate = new DateOnly(2099, 3, 4), IsCustomOrder = true, PaymentStatus = PaymentStatuses.Expired,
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
            "/Owner/CustomRequests?tab=closed", new Dictionary<string, string> { ["requestId"] = id.ToString() }, "/Owner/CustomRequests?handler=ChangePrice");
        string form = await owner.GetStringAsync(changed.Location()!);

        form.Should().Contain("value=\"37\"").And.Contain("value=\"4.15\"").And.Contain("Chapel car park").And.Contain("By the bench")
            .And.Contain("Happy to bake these").And.Contain("value=\"7.00\"").And.Contain("value=\"2099-03-04\"")
            .And.MatchRegex("value=\"14:00\"[^>]*selected");
    }

    /// <summary>What they write and the site's list of bakes have to fit in the order's notes together, and nothing is cut.</summary>
    [Test]
    public async Task ALongNoteAlwaysFitsItsOrder()
    {
        using var factory = new StoreFactory(emailDelivery: new FakeEmail());
        List<int> bakes = [];
        for (int i = 0; i < 6; i++)
        {
            bakes.Add(await factory.SeedProductAsync($"{i}" + new string('n', 199), schedule: false));
        }

        HttpClient customer = await factory.CreateCustomerBrowserAsync("long@example.com");
        (await customer.GetStringAsync("/CustomRequest?reason=date")).Should().MatchRegex($"<textarea[^>]*maxlength=\"{RequestWords.MaxNote}\"");
        async Task<string> SendAsync(int length, int bakeCount)
        {
            var form = new Dictionary<string, string>
            {
                ["Input.RequestType"] = CustomRequestTypes.CustomDate, ["Input.Name"] = "Lou", ["Input.Email"] = "long@example.com",
                ["Input.ApproximateDate"] = "2099-01-02", ["Input.Description"] = new string('x', length - 2) + "\r\nx"
            };
            for (int i = 0; i < bakeCount; i++)
            {
                (form[$"Input.RequestedItems[{i}].ProductId"], form[$"Input.RequestedItems[{i}].Quantity"]) = ($"{bakes[i]}", "2");
            }

            using HttpResponseMessage response = await customer.PostFormAsync("/CustomRequest?reason=date", form, "/CustomRequest");
            return response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadAsStringAsync() : string.Empty;
        }

        (await SendAsync(RequestWords.MaxNote + 1, 0)).Should().Contain($"Keep your note to {RequestWords.MaxNote} characters.");
        int room = RequestWords.RoomFor(Enumerable.Range(0, 6).Select(i => (2, new string('n', 200))));
        room.Should().BeInRange(2000, RequestWords.MaxNote - 1);
        (await SendAsync(room + 1, 6)).Should().Contain($"With that many bakes, keep your note to {room} characters.");
        (await SendAsync(room, 6)).Should().BeEmpty("it was sent");

        CustomRequest request = await factory.QueryDbAsync(db => db.CustomRequests.SingleAsync());
        request.Description.Length.Should().Be(Order.MaxNotes);
        RequestWords.ForOrder(request.Description).Should().Be(request.Description);
    }
}
