using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests.Integration;

/// <summary>Sign-in pages speak plainly and lead back to the cart, and the menu says when something is waiting.</summary>
public class PlainMessagesTests
{
    private const string Account = "/Identity/Account/";

    [Test]
    public async Task ATakenEmailIsExplainedOnce()
    {
        using var factory = new StoreFactory();
        await factory.CreateBrowser().RegisterAsync("taken@example.com");

        string html = await RegisterAsync(factory.CreateBrowser(), "taken@example.com", StoreFactory.CustomerPassword);

        Regex.Count(html, "already an account with this email").Should().Be(1);
        html.Should().NotContain("is already taken");
    }

    [Test]
    public async Task AWeakPasswordListsEverythingItNeedsAtOnce()
    {
        using var factory = new StoreFactory();

        string html = await RegisterAsync(factory.CreateBrowser(), "weak@example.com", "alllowercase");

        html.Should().Contain("Add a symbol, such as ! or ?.").And.Contain("Add a number.").And.Contain("Add an uppercase letter.")
            .And.NotContain("Passwords must");
    }

    [Test]
    public async Task AnEmailWithAnApostropheCanRegister()
    {
        using var factory = new StoreFactory();
        await factory.CreateBrowser().RegisterAsync("pat.o'brien@example.com");
        (await factory.QueryDbAsync(db => db.Users.AnyAsync(u => u.Email == "pat.o'brien@example.com"))).Should().BeTrue();
    }

    [Test]
    public async Task AWrongPasswordAndAnUnknownEmailGetTheSameAnswer()
    {
        using var factory = new StoreFactory();
        await factory.CreateBrowser().RegisterAsync("known@example.com");

        foreach (string email in new[] { "known@example.com", "unknown@example.com" })
        {
            using HttpResponseMessage response = await factory.CreateBrowser().PostFormAsync(
                Account + "Login", new Dictionary<string, string> { ["Input.Email"] = email, ["Input.Password"] = "WrongPassword1!" });
            (await TextAsync(response)).Should().Contain("That email or password isn't right", email);
        }
    }

    [Test]
    public async Task AMadeUpResetCodeGetsTheSameAnswerForAnyEmail()
    {
        using var factory = new StoreFactory();
        await factory.CreateBrowser().RegisterAsync("known@example.com");

        foreach (string email in new[] { "known@example.com", "unknown@example.com" })
        {
            using HttpResponseMessage reset = await ResetAsync(factory.CreateBrowser(), Account + "ResetPassword?code=YWJj", email, "abc");
            reset.StatusCode.Should().Be(HttpStatusCode.OK, email);
            (await TextAsync(reset)).Should().Contain("This link has expired. Ask for a new one.", email);
        }
    }

    [Test]
    public async Task TheOwnerAccountCannotBeDeletedWhileViewingAsACustomer()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        const string page = Account + "Manage/DeletePersonalData";
        string token = await owner.TokenAsync("/Owner");
        (await owner.PostFormAsync("/Owner", [], "/customer-view/start")).Dispose();

        (await TextAsync(owner, page)).Should().Contain("This account runs the bakery");
        using HttpResponseMessage response = await owner.PostAsync(page, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["password"] = StoreFactory.OwnerPassword
        }));

        response.StatusCode.Should().Be(HttpStatusCode.OK, "the page explains why instead of deleting");
        (await factory.QueryDbAsync(db => db.Users.AnyAsync(u => u.Email == StoreFactory.OwnerEmail))).Should().BeTrue();
    }

    [Test]
    public async Task ResettingAPasswordLeadsBackToTheCartEvenAfterBeingLockedOut()
    {
        var email = new FakeEmail();
        using var factory = new StoreFactory(new Dictionary<string, string?> { ["Stripe:PublicOrigin"] = "https://shop.example" }, emailDelivery: email);
        await factory.CreateBrowser().RegisterAsync("locked@example.com");
        await factory.WithDbAsync(async db =>
        {
            IdentityUser user = await db.Users.SingleAsync(u => u.Email == "locked@example.com");
            user.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(15);
            await db.SaveChangesAsync();
        });

        HttpClient visitor = factory.CreateBrowser();
        string login = await TextAsync(visitor, Account + "Login?returnUrl=%2FCart");
        login.Should().Contain("Your cart is saved").And.Contain("ForgotPassword?returnUrl=%2FCart");
        await visitor.PostFormAsync(
            Account + "ForgotPassword?returnUrl=%2FCart", new Dictionary<string, string> { ["Input.Email"] = "locked@example.com" });

        string mail = email.Sent.Single(m => m.Subject.Contains("Reset your password")).PlainText;
        string link = Regex.Match(mail, @"https://shop\.example(/Identity/Account/ResetPassword\S+)").Groups[1].Value;
        string page = await visitor.GetStringAsync(link);
        string code = WebUtility.HtmlDecode(Regex.Match(page, "name=\"Input.Code\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        using HttpResponseMessage reset = await ResetAsync(visitor, link, "locked@example.com", code);
        (await TextAsync(visitor, reset.Location()!)).Should().Contain("Login?returnUrl=%2FCart");

        using HttpResponseMessage signedIn = await visitor.PostFormAsync(
            Account + "Login?returnUrl=%2FCart",
            new Dictionary<string, string> { ["Input.Email"] = "locked@example.com", ["Input.Password"] = "Brand-New-Pass1!" });
        signedIn.Location().Should().Be("/Cart");
    }

    [Test]
    public async Task ARequestIsAnnouncedInTheMenuAndOnTheDashboard()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (await TextAsync(owner, "/Owner")).Should().Contain("Nothing is waiting for you").And.NotContain("waiting for you</span>");

        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(new CustomRequest { Name = "Gail", Email = "gail@example.com", Status = CustomRequestStatuses.New, Description = "Cake" });
            await db.SaveChangesAsync();
        });

        (await TextAsync(owner, "/Owner")).Should().Contain("custom request needs a price").And.Contain("waiting for you</span>");
        (await TextAsync(owner, "/Owner/Settings")).Should().Contain("waiting for you</span>", "every admin page shows it");
    }

    private static async Task<string> RegisterAsync(HttpClient client, string email, string password)
    {
        using HttpResponseMessage response = await client.PostFormAsync(Account + "Register", new Dictionary<string, string>
        {
            ["Input.FullName"] = "Test", ["Input.Email"] = email, ["Input.Password"] = password, ["Input.ConfirmPassword"] = password
        });
        response.StatusCode.Should().Be(HttpStatusCode.OK, "the form comes back with what to fix");
        return await TextAsync(response);
    }

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, string page, string email, string code) =>
        client.PostFormAsync(page, new Dictionary<string, string>
        {
            ["Input.Email"] = email, ["Input.Code"] = code, ["Input.Password"] = "Brand-New-Pass1!", ["Input.ConfirmPassword"] = "Brand-New-Pass1!"
        });

    private static async Task<string> TextAsync(HttpClient client, string page) => WebUtility.HtmlDecode(await client.GetStringAsync(page));

    private static async Task<string> TextAsync(HttpResponseMessage response) => WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
}
