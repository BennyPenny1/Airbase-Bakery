using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Identity")]
public class AccountTests
{
    [Test]
    public async Task RegistrationCannotGrantTheOwnerRole()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();

        await client.PostFormAsync(
            "/Identity/Account/Register",
            new Dictionary<string, string>
            {
                ["Input.FullName"] = "Test Customer",
                ["Input.Email"] = "customer@example.com", ["Input.Password"] = StoreFactory.CustomerPassword,
                ["Input.ConfirmPassword"] = StoreFactory.CustomerPassword, ["Input.Role"] = "Owner"
            });

        (await client.GetAsync("/Owner")).Location().Should().Contain("AccessDenied");
    }

    [Test]
    public async Task SignInAndRegisterPagesUseTheSiteLayout()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();

        foreach (string page in new[] { "/Identity/Account/Login", "/Identity/Account/Register", })
        {
            (await client.GetStringAsync(page)).Should()
                .Contain("site-footer", page)
                .And.NotContain("external authentication", page);
        }
    }

    [Test]
    public async Task OrdersMessagesAndSettingsAreTabsUnderAccount()
    {
        using var factory = new StoreFactory();
        HttpClient customer = await factory.CreateCustomerBrowserAsync();
        foreach (string page in new[] { "/Orders", "/Messages", "/Identity/Account/Manage/Notifications", "/Identity/Account/Manage", "/Identity/Account/Manage/Email" })
        {
            string html = await customer.GetStringAsync(page);
            foreach (string tab in new[] { "/Orders", "/Messages", "/Identity/Account/Manage/Notifications", "/Identity/Account/Manage" })
            {
                html.Should().MatchRegex($"class=\"seg-btn[^>]*href=\"{tab}\"", $"{page} links to {tab}");
            }
        }

        string settings = await customer.GetStringAsync("/Identity/Account/Manage");
        foreach (string row in new[] { "Email", "ChangePassword", "TwoStep", "PersonalData" })
        {
            settings.Should().Contain($"href=\"/Identity/Account/Manage/{row}\"");
        }
    }

    [Test]
    public async Task OwnerSeesOwnerToolsInAccountSettings()
    {
        using var factory = new StoreFactory();
        HttpClient client = factory.CreateBrowser();
        await client.SignInAsOwnerAsync();

        (await client.GetStringAsync("/Identity/Account/Manage/ChangePassword")).Should()
            .Contain("Account settings")
            .And.Contain("Owner tools");
    }
}
