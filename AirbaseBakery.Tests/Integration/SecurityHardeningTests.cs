using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Security")]
public class SecurityHardeningTests
{
    [Test]
    public async Task ResponsesIncludeStandardSecurityHeaders()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();

        using HttpResponseMessage response = await client.GetAsync("/");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.GetValues("X-Content-Type-Options").Should().ContainSingle().Which.Should().Be("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().ContainSingle().Which.Should().Be("DENY");
        response.Headers.GetValues("Referrer-Policy").Should().ContainSingle().Which.Should().Be("strict-origin-when-cross-origin");
        response.Headers.GetValues("Permissions-Policy").Should().ContainSingle();
        response.Headers.GetValues("Content-Security-Policy").Should().ContainSingle()
            .Which.Should().Contain("frame-ancestors 'none'").And.Contain("script-src 'self' https://js.stripe.com;");
    }

    /// <summary>Forms nobody can send from the pages themselves. They are refused, and must not crash the site.</summary>
    [Test]
    public async Task MadeUpFormValuesAreRefusedWithoutAnError()
    {
        using var factory = new StoreFactory();
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        (string Page, string Form, string Field, string Value)[] forms =
        [
            ("/Identity/Account/Login", "/Identity/Account/Login", "Input.RememberMe", "abc"),
            ("/Identity/Account/Register", "/Identity/Account/Register", "Input.NotifyNewPickupDates", "abc"),
            ("/Owner/Promos", "/Owner/Promos?handler=Create", "Input.OncePerCustomer", "abc"),
            ("/Owner/Promos", "/Owner/Promos?handler=Create", "Input.GiftCost", "99999999999999999999"),
            ("/Owner/Promos", "/Owner/Promos?handler=Create", "Input.Steps.Index", "abc")
        ];
        foreach ((string page, string form, string field, string value) in forms)
        {
            HttpClient client = page.StartsWith("/Owner", StringComparison.Ordinal) ? owner : factory.CreateBrowser();
            var fields = new Dictionary<string, string> { ["Input.DiscountType"] = PromoKinds.Amount, [field] = value };

            using HttpResponseMessage response = await client.PostFormAsync(form, fields, page);

            response.StatusCode.Should().Be(HttpStatusCode.OK, $"{field} on {page} should show the form again");
        }

        (await factory.QueryDbAsync(db => db.PromoCodes.CountAsync())).Should().Be(0);
    }

    /// <summary>The CSP blocks inline scripts, so one added to a page would silently do nothing.</summary>
    [Test]
    public async Task StorefrontAndOwnerPagesHaveNoInlineScripts()
    {
        using var factory = new StoreFactory();
        await factory.SeedProductAsync("Roll", 500);
        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        HttpClient customer = factory.CreateBrowser();
        await customer.RegisterAsync("customer@example.com", fullName: "Cam Customer");
        string[] pages =
        [
            "/", "/Catalog", "/Cart", "/Contact", "/About", "/CustomRequest", "/Orders", "/Owner", "/Owner/Orders", "/Owner/Calendar",
            "/Owner/PickupDates", "/Owner/PickupDateWizard", "/Owner/Planner", "/Owner/Kitchen?bake=1", "/Owner/Cookbook", "/Owner/RecipeCleanup", "/Owner/IngredientPrices", "/Owner/RecipePart", "/Owner/AiSetup", "/Owner/Products", "/Owner/ProductEdit", "/Owner/Promos",
            "/Owner/CustomRequests", "/Owner/PrivatePickup", "/Owner/Emails", "/Owner/Financials", "/Owner/Theme", "/Owner/Seasons", "/Owner/Season?key=christmas", "/Owner/SiteContent", "/Owner/Settings",
            "/Identity/Account/Manage", "/Identity/Account/Manage/TwoStep"
        ];
        foreach (string page in pages)
        {
            string html = await (page.StartsWith("/Owner", StringComparison.Ordinal) ? owner : customer).GetStringAsync(page);
            System.Text.RegularExpressions.Regex.IsMatch(html, @"<script(?![^>]*(\bsrc=|type=""application/(json|ld&#x2B;json)""))[^>]*>").Should().BeFalse($"{page} has an inline script");
            System.Text.RegularExpressions.Regex.IsMatch(html, @"<[a-z][^>]*\son[a-z]+=").Should().BeFalse($"{page} has an inline event handler");
        }
    }

    [Test]
    public async Task SigningInNeverRedirectsToAnotherSite()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync("local@example.com");
        await client.PostEmptyFormAsync("/", "/Identity/Account/Logout");

        using HttpResponseMessage response = await client.PostFormAsync(
            "/Identity/Account/Login",
            new Dictionary<string, string> { ["Input.Email"] = "local@example.com", ["Input.Password"] = StoreFactory.CustomerPassword },
            "/Identity/Account/Login?returnUrl=https://evil.example/");

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Location().Should().Be("/");
    }

    [Test]
    public async Task RepeatedFailedLoginsLockOutTheAccount()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync("lockout@example.com");
        await client.PostEmptyFormAsync("/", "/Identity/Account/Logout");

        HttpResponseMessage? lastResponse = null;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            lastResponse?.Dispose();
            lastResponse = await client.PostFormAsync(
                "/Identity/Account/Login",
                new Dictionary<string, string>
                {
                    ["Input.Email"] = "lockout@example.com",
                    ["Input.Password"] = "WrongPassword123!"
                });
        }

        using (lastResponse)
        {
            lastResponse!.StatusCode.Should().Be(HttpStatusCode.Redirect);
            lastResponse.Location().Should().Contain("Lockout");
        }

        // Even the real password must be rejected while locked out.
        using HttpResponseMessage whileLocked = await client.PostFormAsync(
            "/Identity/Account/Login",
            new Dictionary<string, string>
            {
                ["Input.Email"] = "lockout@example.com",
                ["Input.Password"] = StoreFactory.CustomerPassword
            });
        whileLocked.StatusCode.Should().Be(HttpStatusCode.Redirect);
        whileLocked.Location().Should().Contain("Lockout");
    }

    [Test]
    public async Task PasswordsShorterThanTenCharactersAreRejectedOnRegistration()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();

        using HttpResponseMessage response = await client.PostFormAsync(
            "/Identity/Account/Register",
            new Dictionary<string, string>
            {
                ["Input.Email"] = "shortpw@example.com",
                ["Input.Password"] = "Short1!a",
                ["Input.ConfirmPassword"] = "Short1!a"
            });

        response.StatusCode.Should().Be(HttpStatusCode.OK, "registration form re-renders with validation errors");
        (await factory.QueryDbAsync(db => db.Users.AnyAsync(u => u.Email == "shortpw@example.com"))).Should().BeFalse();
    }

    [Test]
    public async Task CustomRequestRateLimiterBlocksExcessiveSubmissions()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateCustomerBrowserAsync();

        for (int i = 0; i < 20; i++)
        {
            using HttpResponseMessage ok = await client.PostFormAsync(
                "/CustomRequest",
                new Dictionary<string, string>
                {
                    ["Input.Name"] = $"Guest {i}",
                    ["Input.Email"] = $"guest{i}@example.com",
                    ["Input.Description"] = "Birthday cake"
                });
            ok.StatusCode.Should().Be(HttpStatusCode.Redirect);
        }

        using HttpResponseMessage throttled = await client.PostFormAsync(
            "/CustomRequest",
            new Dictionary<string, string>
            {
                ["Input.Name"] = "Guest 21",
                ["Input.Email"] = "guest21@example.com",
                ["Input.Description"] = "Spam"
            });
        throttled.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await throttled.Content.ReadAsStringAsync()).Should().Contain("Too many tries").And.NotContain("Something went wrong");
    }

    [Test]
    public async Task CustomRequestRejectsMailtoInjectionCharactersInEmail()
    {
        using var factory = new StoreFactory();
        HttpClient client = await factory.CreateCustomerBrowserAsync();

        using HttpResponseMessage response = await client.PostFormAsync(
            "/CustomRequest",
            new Dictionary<string, string>
            {
                ["Input.Name"] = "Attacker",
                ["Input.Email"] = "victim@example.com?bcc=evil@example.com",
                ["Input.Description"] = "Cake"
            });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(0);
    }

    [Test]
    public async Task OwnerCanDeleteCustomRequestAndRemoveItsStoredImages()
    {
        using var factory = new StoreFactory();
        HttpClient guest = await factory.CreateCustomerBrowserAsync();

        byte[] png = await TestIcons.PngAsync();
        using HttpResponseMessage submit = await guest.PostMultipartAsync(
            "/CustomRequest",
            new Dictionary<string, string>
            {
                ["Input.Name"] = "Guest",
                ["Input.Email"] = "guest@example.com",
                ["Input.Description"] = "Custom cake"
            },
            ("Input.Photos", png, "inspo.png"));
        submit.StatusCode.Should().Be(HttpStatusCode.Redirect);

        CustomRequest saved = await factory.QueryDbAsync(db => db.CustomRequests.Include(x => x.Images).SingleAsync());
        string imageFile = Path.Combine(factory.ImageDirectory, saved.Images.Single().ImagePath);
        File.Exists(imageFile).Should().BeTrue();

        HttpClient owner = await factory.CreateOwnerBrowserAsync();
        using HttpResponseMessage deleted = await owner.PostEmptyFormAsync(
            "/Owner/CustomRequests",
            $"/Owner/CustomRequests?handler=Delete&requestId={saved.Id}&tab=new");
        deleted.StatusCode.Should().Be(HttpStatusCode.Redirect);

        (await factory.QueryDbAsync(db => db.CustomRequests.CountAsync())).Should().Be(0);
        File.Exists(imageFile).Should().BeFalse();
    }

    [Test]
    public async Task ErrorPageDoesNotDiscloseDevelopmentModeInstructions()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();

        string html = await client.GetStringAsync("/Error");

        html.Should().Contain("Something went wrong")
            .And.NotContain("Development Mode")
            .And.NotContain("ASPNETCORE_ENVIRONMENT");
    }

    /// <summary>The built-in pages would switch two-step sign-in off, or send email, without asking for a password.</summary>
    [TestCase("ResetAuthenticator")]
    [TestCase("Disable2fa")]
    [TestCase("SetPassword")]
    [TestCase("DownloadPersonalData")]
    [TestCase("GenerateRecoveryCodes")]
    [TestCase("EnableAuthenticator")]
    [TestCase("TwoFactorAuthentication")]
    [TestCase("ShowRecoveryCodes")]
    [TestCase("ExternalLogins")]
    public async Task UnusedBuiltInAccountSettingsPagesAreGone(string page)
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync("settings@example.com", "BakeryTest123!");

        using HttpResponseMessage response = await client.GetAsync("/Identity/Account/Manage/" + page);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        using HttpResponseMessage posted = await client.PostFormAsync(
            "/Contact",
            new Dictionary<string, string>(),
            "/Identity/Account/Manage/" + page);
        posted.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
    }

    [TestCase("LoginWithRecoveryCode")]
    [TestCase("ResendEmailConfirmation")]
    [TestCase("RegisterConfirmation?email=owner@example.com")]
    [TestCase("ExternalLogin")]
    public async Task UnusedBuiltInSignInPagesAreGone(string page)
    {
        using var factory = new StoreFactory();
        using HttpResponseMessage response = await factory.CreateBrowser().GetAsync("/Identity/Account/" + page);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [TestCase("Email")]
    [TestCase("ChangePassword")]
    [TestCase("PersonalData")]
    [TestCase("DeletePersonalData")]
    [TestCase("")]
    [TestCase("TwoStep")]
    public async Task AccountPagesInTheMenuStillWork(string page)
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.RegisterAsync("settings@example.com", "BakeryTest123!");

        using HttpResponseMessage response = await client.GetAsync("/Identity/Account/Manage/" + page);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>Anyone can register with an address they don't own, so a matching address must not reveal a quote.</summary>
    [Test]
    public async Task RegisteringWithSomeoneElsesEmailDoesNotShowTheirQuote()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.CustomRequests.Add(new CustomRequest
            {
                Name = "Guest",
                Email = "guest@example.com",
                Description = "Tray",
                QuoteToken = "private-quote-token",
                Status = CustomRequestStatuses.Quoted,
                Order = new Order
                {
                    CustomerId = "guest:1",
                    IsCustomOrder = true,
                    PaymentStatus = PaymentStatuses.Pending,
                    PickupDate = StoreFactory.OpenPickupDate
                }
            });
            await db.SaveChangesAsync();
        });
        HttpClient stranger = factory.CreateBrowser();
        await stranger.RegisterAsync("guest@example.com", "BakeryTest123!", confirm: false);

        (await stranger.GetStringAsync("/Orders")).Should().NotContain("private-quote-token");
        (await stranger.GetStringAsync("/Cart")).Should().NotContain("private-quote-token");
    }

    [Test]
    public async Task PasswordResetEmailsCannotBeSentOverAndOver()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        var statuses = new List<HttpStatusCode>();
        for (int i = 0; i < 6; i++)
        {
            using HttpResponseMessage response = await client.PostFormAsync(
                "/Identity/Account/ForgotPassword",
                new Dictionary<string, string> { ["Input.Email"] = "someone@example.com" });
            statuses.Add(response.StatusCode);
        }

        statuses.Take(5).Should().OnlyContain(s => s == HttpStatusCode.Redirect);
        statuses[5].Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Test]
    public async Task PagesAreCompressed()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.AcceptEncoding.ParseAdd("br, gzip");

        using HttpResponseMessage response = await client.SendAsync(request);
        response.Content.Headers.ContentEncoding.Should().Contain("br");
    }

    [Test]
    public async Task ExportedSubscribersCannotRunAsSpreadsheetFormulas()
    {
        using var factory = new StoreFactory();
        await factory.WithDbAsync(async db =>
        {
            db.PickupSubscribers.Add(new PickupSubscriber
            {
                Email = "=hyperlink(1)@example.com", Name = "+1,\"x\"", UnsubscribeToken = "t", IsSubscribed = true
            });
            await db.SaveChangesAsync();
        });
        HttpClient owner = await factory.CreateOwnerBrowserAsync();

        string csv = await owner.GetStringAsync("/Owner/Emails?handler=ExportSubscribersCsv");
        csv.Should().Contain("\n'=hyperlink(1)@example.com,\"'+1,\"\"x\"\"\",Subscribed");
    }

    [Test]
    public async Task MissingPagesSayNotFoundInsteadOfAnError()
    {
        using var factory = new StoreFactory();
        using HttpResponseMessage response = await factory.CreateBrowser().GetAsync("/no-such-page");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Page not found").And.NotContain("Something went wrong");

        await factory.SeedProductAsync("Classic Roll", 500);
        (await (await factory.CreateBrowser().GetAsync("/no-such-page")).Content.ReadAsStringAsync()).Should().Contain("/media/above.png?w=480", "a bake from above is the zero of 404");
    }
}
