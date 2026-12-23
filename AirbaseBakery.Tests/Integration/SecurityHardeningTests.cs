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
            .Which.Should().Contain("frame-ancestors 'none'");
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
        HttpClient client = factory.CreateBrowser();

        for (int i = 0; i < 5; i++)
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
                ["Input.Name"] = "Guest 6",
                ["Input.Email"] = "guest6@example.com",
                ["Input.Description"] = "Spam"
            });
        throttled.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Test]
    public async Task CustomRequestRejectsMailtoInjectionCharactersInEmail()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();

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
        HttpClient guest = factory.CreateBrowser();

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
            "/Owner/Orders?tab=requests",
            $"/Owner/Orders?handler=DeleteRequest&id={saved.Id}&tab=requests");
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
}
