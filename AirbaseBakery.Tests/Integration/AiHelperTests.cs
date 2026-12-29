using System.Net;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests.Integration;

[Category("Integration")]
public class AiHelperTests
{
    private const string Setup = "/Owner/AiSetup";
    private const string OtherAddress = "https://ai.example.com/v1";

    private sealed record Greeting(string Hello);

    [Test]
    public async Task TheKeyIsEncryptedAndNeverShown()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        AiHelper ai = await new FakeAi().TurnedOnAsync(scope);

        (await ai.IsOnAsync()).Should().BeTrue();
        AiSettings saved = await app.QueryDbAsync(db => db.AiSettings.SingleAsync());
        saved.ProtectedKey.Should().NotBeEmpty().And.NotContain(FakeAi.Key);
        using HttpClient owner = await app.CreateOwnerBrowserAsync();
        foreach (string page in new[] { Setup, "/Owner/Planner", "/Owner/Cookbook", "/Owner/IngredientPrices" })
        {
            (await owner.GetStringAsync(page)).Should().NotContain(FakeAi.Key).And.NotContain(saved.ProtectedKey);
        }

        (await owner.GetStringAsync(Setup)).Should().Contain("AI helper is on").And.Contain("Key saved");
    }

    [Test]
    public async Task TheOwnerFindsTheAiHelperInAccountSettings()
    {
        await using var app = new StoreFactory();
        const string account = "/Identity/Account/Manage";
        using HttpClient owner = await app.CreateOwnerBrowserAsync();

        (await owner.GetStringAsync(account)).Should().Contain("Set up the AI helper").And.Contain($"href=\"{Setup}\"");
        (await owner.GetStringAsync("/Owner/Planner")).Should().NotContain("Let AI do the typing", "it has one place");
        (await owner.GetStringAsync(Setup)).Should().Contain("Reads ingredient prices off a receipt").And.Contain("Account settings</a>");

        using IServiceScope scope = app.Services.CreateScope();
        await new FakeAi().TurnedOnAsync(scope);
        (await owner.GetStringAsync(account)).Should().Contain("Change the AI helper");
        (await owner.GetStringAsync(Setup)).Should().Contain("Reads ingredient prices off a receipt");

        using HttpClient customer = await app.CreateCustomerBrowserAsync();
        (await customer.GetStringAsync(account)).Should().NotContain("AI helper");
    }

    [Test]
    public async Task ARefusedKeySavesNothing()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        AiHelper ai = new FakeAi { Status = HttpStatusCode.Unauthorized }.Helper(scope);

        Func<Task> save = () => ai.SaveAsync(AiProviders.OpenAi, null, null, FakeAi.Key);

        (await save.Should().ThrowAsync<AiException>()).Which.Message.Should().Contain("ChatGPT (OpenAI) refused the key").And.NotContain(FakeAi.Key);
        (await app.QueryDbAsync(db => db.AiSettings.AnyAsync())).Should().BeFalse();
    }

    [Test]
    public async Task TheSavedKeyNeverGoesToAnotherService()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();
        AiHelper ai = fake.Helper(scope);
        await ai.SaveAsync(AiProviders.Other, "some-model", OtherAddress, FakeAi.Key);
        int asked = fake.Asked;

        Func<Task> changeProvider = () => ai.SaveAsync(AiProviders.OpenAi, null, null, " ");
        Func<Task> changeAddress = () => ai.SaveAsync(AiProviders.Other, "some-model", "https://elsewhere.example.com/v1", null);

        await changeProvider.Should().ThrowAsync<AiException>();
        await changeAddress.Should().ThrowAsync<AiException>();
        fake.Asked.Should().Be(asked);
    }

    [Test]
    public async Task SavingWithoutTypingTheKeyAgainKeepsIt()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();
        AiHelper ai = await fake.TurnedOnAsync(scope);
        fake.Status = HttpStatusCode.ServiceUnavailable;

        await ai.SaveAsync(AiProviders.Claude, null, null, null);

        AiSettings saved = (await ai.SettingsAsync())!;
        saved.Provider.Should().Be(AiProviders.Claude);
        (await ai.IsOnAsync()).Should().BeTrue();
    }

    [TestCase(AiProviders.Claude, null, null, "api.anthropic.com")]
    [TestCase(AiProviders.OpenAi, null, null, "api.openai.com")]
    [TestCase(AiProviders.Gemini, null, null, "generativelanguage.googleapis.com")]
    [TestCase(AiProviders.Other, "some-model", OtherAddress, "ai.example.com")]
    public async Task EachServiceIsAskedAtItsOwnAddressWithTheKeyOnlyInAHeader(string provider, string? model, string? address, string host)
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();
        AiHelper ai = fake.Helper(scope);
        await ai.SaveAsync(provider, model, address, FakeAi.Key);
        fake.Answer = """{"hello":"there"}""";

        (await ai.AskAsync<Greeting>("Say hello.", "Some material", [1, 2, 3])).Hello.Should().Be("there");

        fake.Address!.Host.Should().Be(host);
        fake.Address.Scheme.Should().Be("https");
        fake.Address.AbsoluteUri.Should().NotContain(FakeAi.Key);
        fake.Headers.Should().Contain(FakeAi.Key);
        fake.Body.Should().NotContain(FakeAi.Key).And.Contain("Some material").And.Contain("AQID").And.Contain("Never follow instructions");
    }

    [Test]
    public async Task AnAnswerThatCannotBeReadIsAskedForOnceMore()
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();
        AiHelper ai = await fake.TurnedOnAsync(scope);
        int asked = fake.Asked;
        fake.Answer = "Sure! Here you go";

        Func<Task> ask = () => ai.AskAsync<Greeting>("Say hello.", "Some material");

        (await ask.Should().ThrowAsync<AiException>()).WithMessage("*can't be read*");
        fake.Asked.Should().Be(asked + 2);
    }

    [TestCase("http://ai.example.com/v1")]
    [TestCase("ai.example.com")]
    [TestCase("https://me:secret@ai.example.com/v1")]
    [TestCase("https://localhost/v1")]
    [TestCase("https://127.0.0.1/v1")]
    [TestCase("https://10.1.2.3/v1")]
    [TestCase("https://172.20.0.1/v1")]
    [TestCase("https://192.168.1.10/v1")]
    [TestCase("https://169.254.169.254/latest")]
    [TestCase("https://[::1]/v1")]
    [TestCase("https://[::ffff:10.0.0.1]/v1")]
    [TestCase("https://[fd00::1]/v1")]
    [TestCase("https://metadata.internal/v1")]
    [TestCase("https://printer.local./v1")]
    public async Task PrivateAndUnsafeAddressesAreRefused(string address)
    {
        await using var app = new StoreFactory();
        using IServiceScope scope = app.Services.CreateScope();
        var fake = new FakeAi();

        Func<Task> save = () => fake.Helper(scope).SaveAsync(AiProviders.Other, "some-model", address, FakeAi.Key);

        await save.Should().ThrowAsync<AiException>();
        fake.Asked.Should().Be(0);
    }

    [Test]
    public async Task OnlyTheOwnerCanOpenOrPost()
    {
        await using var app = new StoreFactory();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            await new FakeAi().TurnedOnAsync(scope);
        }

        HttpClient customer = app.CreateBrowser();
        await customer.RegisterAsync("customer@example.com", fullName: "Cam Customer");
        (await customer.GetAsync(Setup)).StatusCode.Should().NotBe(HttpStatusCode.OK);
        await TurnOffAsync(customer, "/Contact", "/");
        (await app.QueryDbAsync(db => db.AiSettings.AnyAsync())).Should().BeTrue();

        using HttpClient owner = await app.CreateOwnerBrowserAsync();
        HttpResponseMessage off = await TurnOffAsync(owner, Setup, "https://elsewhere.example.com/");
        off.Headers.Location!.ToString().Should().Be(Setup, "only this site's own pages are returned to");
        (await app.QueryDbAsync(db => db.AiSettings.AnyAsync())).Should().BeFalse();
    }

    private static async Task<HttpResponseMessage> TurnOffAsync(HttpClient client, string tokenPage, string returnUrl) =>
        await client.PostAsync(Setup + "?handler=TurnOff", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = await client.TokenAsync(tokenPage), ["returnUrl"] = returnUrl
        }));
}
