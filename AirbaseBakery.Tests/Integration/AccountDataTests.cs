using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>The site's own account pages: taking a copy of your data, deleting your account, and changing sign-in details.</summary>
public class AccountDataTests
{
    private const string Manage = "/Identity/Account/Manage/";
    private const string Email = "leaving@example.com";

    [Test]
    public async Task TheCopyHoldsTheCustomersOwnDetailsAndOrders()
    {
        using var factory = new StoreFactory();
        HttpClient customer = await CustomerWithOrderAsync(factory);

        using HttpResponseMessage file = await customer.PostFormAsync(Manage + "PersonalData", new Dictionary<string, string>(), Manage + "PersonalData?handler=Download");

        file.Content.Headers.ContentDisposition!.FileName.Should().Be("my-airbase-bakery-data.json");
        JsonElement copy = JsonDocument.Parse(await file.Content.ReadAsStringAsync()).RootElement;
        copy.GetProperty("Email").GetString().Should().Be(Email);
        copy.GetProperty("Orders").EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("Items")[0].GetString().Should().Be("4 × Classic Roll");
    }

    [Test]
    public async Task DeletingNeedsThePasswordThenRemovesEverythingButTheOrder()
    {
        using var factory = new StoreFactory();
        HttpClient customer = await CustomerWithOrderAsync(factory);
        await factory.WithDbAsync(async db =>
        {
            string id = await db.Users.Where(u => u.Email == Email).Select(u => u.Id).SingleAsync();
            db.PickupSubscribers.RemoveRange(db.PickupSubscribers);
            db.PickupSubscribers.Add(new PickupSubscriber { Email = Email, UserId = id, UnsubscribeToken = "token" });
            await db.SaveChangesAsync();
        });
        (await customer.GetStringAsync(Manage + "DeletePersonalData")).Should().Contain("1 order");

        using HttpResponseMessage wrong = await DeleteAsync(customer, "NotMyPassword1!");
        WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync()).Should().Contain("That password isn't right.");
        (await factory.QueryDbAsync(db => db.Users.CountAsync(u => u.Email == Email))).Should().Be(1);

        using HttpResponseMessage done = await DeleteAsync(customer, StoreFactory.CustomerPassword);
        done.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.Users.CountAsync(u => u.Email == Email))).Should().Be(0);
        (await customer.GetStringAsync("/")).Should().Contain("Your account is deleted");
        (await factory.QueryDbAsync(db => db.CustomerProfiles.CountAsync())).Should().Be(0);
        (await factory.QueryDbAsync(db => db.PickupSubscribers.CountAsync())).Should().Be(0);
        (await factory.QueryDbAsync(db => db.Orders.CountAsync())).Should().Be(1);
        (await customer.GetAsync(Manage + "PersonalData")).StatusCode.Should().Be(HttpStatusCode.Redirect, "they are signed out");
    }

    [Test]
    public async Task TheOwnerCannotDeleteTheBakerysOnlyAccount()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        using HttpResponseMessage response = await owner.PostFormAsync(
            Manage + "PersonalData", new Dictionary<string, string> { ["password"] = StoreFactory.OwnerPassword }, Manage + "DeletePersonalData");

        (await response.Content.ReadAsStringAsync()).Should().Contain("runs the bakery");
        (await factory.QueryDbAsync(db => db.Users.CountAsync())).Should().Be(1);
    }

    [Test]
    public async Task ANewEmailTakesEffectOnlyOnceItsLinkIsOpened()
    {
        var sent = new FakeEmail();
        using var factory = new StoreFactory(emailDelivery: sent);
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync(Email);

        using HttpResponseMessage asked = await customer.PostFormAsync(Manage + "Email", new Dictionary<string, string>
        {
            ["Input.NewEmail"] = "new@example.com",
            ["Input.Password"] = StoreFactory.CustomerPassword
        });
        asked.StatusCode.Should().Be(HttpStatusCode.Redirect);
        (await factory.QueryDbAsync(db => db.Users.CountAsync(u => u.Email == Email))).Should().Be(1);

        EmailMessage message = sent.Sent.Single(m => m.To == "new@example.com");
        string link = WebUtility.HtmlDecode(Regex.Match(message.Html!, "href=\"([^\"]*ConfirmEmailChange[^\"]*)\"").Groups[1].Value);
        string path = new Uri(link).PathAndQuery;
        string other = path.Replace("email=new", "email=other");
        using HttpResponseMessage wrong = await customer.PostEmptyFormAsync(other, other);
        (await wrong.Content.ReadAsStringAsync()).Should().Contain("did not work", "the link only works for the address it was sent to");

        (await customer.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.QueryDbAsync(db => db.Users.CountAsync(u => u.Email == Email))).Should().Be(1, "mail programs open links to check them");
        (await customer.PostEmptyFormAsync(path, path)).StatusCode.Should().Be(HttpStatusCode.Redirect);
        IdentityUserEmail saved = await factory.QueryDbAsync(db => db.Users
            .Where(u => u.Email == "new@example.com").Select(u => new IdentityUserEmail(u.Email!, u.UserName!)).SingleAsync());
        saved.UserName.Should().Be("new@example.com");
    }

    [Test]
    public async Task ChangingThePasswordNeedsTheOldOne()
    {
        using var factory = new StoreFactory();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync(Email);

        (await ChangeAsync("WrongOldPassword1!")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ChangeAsync(StoreFactory.CustomerPassword)).StatusCode.Should().Be(HttpStatusCode.Redirect);

        HttpClient again = factory.CreateBrowser();
        await again.SignInAsync(Email, "BrandNewPassword1!");
        (await again.GetAsync(Manage + "ChangePassword")).StatusCode.Should().Be(HttpStatusCode.OK);

        Task<HttpResponseMessage> ChangeAsync(string old) => customer.PostFormAsync(Manage + "ChangePassword", new Dictionary<string, string>
        {
            ["Input.OldPassword"] = old,
            ["Input.NewPassword"] = "BrandNewPassword1!",
            ["Input.ConfirmPassword"] = "BrandNewPassword1!"
        });
    }

    private sealed record IdentityUserEmail(string Email, string UserName);

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient customer, string password) =>
        customer.PostFormAsync(Manage + "DeletePersonalData", new Dictionary<string, string> { ["password"] = password });

    private static async Task<HttpClient> CustomerWithOrderAsync(StoreFactory factory)
    {
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync(Email);
        await factory.WithDbAsync(async db =>
        {
            db.Orders.Add(new Order
            {
                CustomerId = await db.Users.Where(u => u.Email == Email).Select(u => u.Id).SingleAsync(),
                PickupDate = StoreFactory.OpenPickupDate,
                PaymentStatus = PaymentStatuses.Paid,
                Items = [new OrderItem { ProductName = "Classic Roll", Quantity = 4, UnitPriceCents = 500 }]
            });
            await db.SaveChangesAsync();
        });
        return customer;
    }
}
