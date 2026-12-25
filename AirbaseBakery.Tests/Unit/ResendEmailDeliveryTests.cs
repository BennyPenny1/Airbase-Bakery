using System.Net;
using System.Text;
using System.Text.Json;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Resend;
using EmailMessage = AirbaseBakery.Core.Email.EmailMessage;

namespace AirbaseBakery.Tests;

/// <summary>Runs the real Resend client against canned HTTP responses.</summary>
[Category("Unit")]
public class ResendEmailDeliveryTests
{
    private const string Accepted = """{"id":"49a3999c-0ce1-4ea6-ab68-afcd6dc2e794"}""";
    private const string BatchAccepted = """{"data":[{"id":"49a3999c-0ce1-4ea6-ab68-afcd6dc2e794"}]}""";

    private static string Error(int status, string name, string message) =>
        JsonSerializer.Serialize(new { statusCode = status, name, message });

    [Test]
    public async Task SendsFromTheNamedSender()
    {
        var api = new FakeResend((200, Accepted));

        await Delivery(api).SendAsync(Message("fan@example.com"));

        FakeResend.Call call = api.Calls.Should().ContainSingle().Subject;
        call.Path.Should().Be("/emails");
        using JsonDocument body = JsonDocument.Parse(call.Body);
        body.RootElement.GetProperty("from").GetString().Should().Be("Airbase Bakery <hq@airbasebakery.com>");
        body.RootElement.GetProperty("to")[0].GetString().Should().Be("fan@example.com");
    }

    [TestCase(401, "validation_error", "API key is invalid", "*rejected the API key*")]
    [TestCase(400, "validation_error", "API key is invalid", "*rejected the API key*")]
    [TestCase(403, "restricted_api_key", "The API key is not active", "*rejected the API key*")]
    [TestCase(403, "suspended_api_key", "The API key is suspended", "*rejected the API key*")]
    [TestCase(403, "validation_error", "The airbasebakery.com domain is not verified.", "*Verify that domain in Resend*")]
    [TestCase(429, "daily_quota_exceeded", "Quota exceeded", "*sending limit is used up*")]
    public async Task ExplainsProblemsTheOwnerMustFixWithoutRetrying(int status, string name, string message, string expected)
    {
        var api = new FakeResend((status, Error(status, name, message)));

        EmailDeliveryException error = (await FluentActions.Awaiting(() => Delivery(api).SendAsync(Message("a@example.com")))
            .Should().ThrowAsync<EmailDeliveryException>().WithMessage(expected)).Which;

        api.Calls.Should().ContainSingle();
        error.ToString().Should().NotContain(FakeResend.Key);
    }

    [TestCase(429, "rate_limit_exceeded")]
    [TestCase(409, "concurrent_idempotent_requests")]
    [TestCase(503, "service_unavailable")]
    public async Task RetriesAShortLivedFailureWithTheSameIdempotencyKey(int status, string name)
    {
        var api = new FakeResend((status, Error(status, name, "Later")), (200, Accepted));

        await Delivery(api).SendAsync(Message("a@example.com"));

        api.Calls.Should().HaveCount(2);
        api.Calls.Select(c => c.IdempotencyKey).Distinct().Should().ContainSingle().Which.Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task GivesUpWhenTheRateLimitNeverClears()
    {
        var api = new FakeResend((429, Error(429, "rate_limit_exceeded", "Slow down")));

        await FluentActions.Awaiting(() => Delivery(api).SendAsync(Message("a@example.com")))
            .Should().ThrowAsync<EmailDeliveryException>().WithMessage("*Wait a few minutes*");

        api.Calls.Should().HaveCount(5);
    }

    [Test]
    public async Task SplitsAMailingIntoBatchesWithTheirOwnKeys()
    {
        var api = new FakeResend((200, BatchAccepted));

        IReadOnlyList<EmailDeliveryException?> failures = await Delivery(api).SendAllAsync(Messages(150));

        failures.Should().HaveCount(150).And.OnlyContain(f => f == null);
        api.Calls.Select(c => JsonDocument.Parse(c.Body).RootElement.GetArrayLength()).Should().Equal(100, 50);
        api.Calls.Select(c => c.IdempotencyKey).Should().OnlyHaveUniqueItems();
    }

    [Test]
    public async Task ReportsOnlyTheRefusedEmailsOfABatch()
    {
        var api = new FakeResend(
            (200, BatchAccepted),
            (200, """{"data":[{"id":"49a3999c-0ce1-4ea6-ab68-afcd6dc2e794"}],"errors":[{"index":1,"message":"Invalid `to` field."}]}"""));

        IReadOnlyList<EmailDeliveryException?> failures = await Delivery(api).SendAllAsync(Messages(103));

        failures.Select((failure, index) => (failure, index)).Where(x => x.failure is not null).Select(x => x.index)
            .Should().Equal(101);
    }

    [Test]
    public async Task UsesUpTheRestOfTheLimitThenStops()
    {
        (int, string) usedUp = (429, Error(429, "daily_quota_exceeded", "Quota exceeded"));
        var api = new FakeResend((200, BatchAccepted), usedUp, (200, """{"id":"49a3999c-0ce1-4ea6-ab68-afcd6dc2e794"}"""), usedUp);

        IReadOnlyList<EmailDeliveryException?> failures = await Delivery(api).SendAllAsync(Messages(350));

        failures.Count(f => f is null).Should().Be(101, "a full batch didn't fit, but one email still did");
        failures[^1]!.Message.Should().Contain("sending limit is used up");
        api.Calls.Should().HaveCount(4);
    }

    [Test]
    public async Task RefusedAddressDoesNotStopTheRestOfALimitedBatch()
    {
        (int, string) sent = (200, """{"id":"49a3999c-0ce1-4ea6-ab68-afcd6dc2e794"}""");
        var api = new FakeResend((429, Error(429, "daily_quota_exceeded", "Quota exceeded")), sent, (422, Error(422, "validation_error", "Invalid `to` field.")), sent);

        IReadOnlyList<EmailDeliveryException?> failures = await Delivery(api).SendAllAsync(Messages(3));

        failures.Select(f => f is null).Should().Equal(true, false, true);
    }

    [TestCase("Resned", "Bakery <hq@example.com>", "owner@example.com", "Email:Provider")]
    [TestCase("Resend", "", "owner@example.com", "Email:From")]
    [TestCase("Resend", "Bakery <hq@example.com>", "", "Email:Owner")]
    public void RejectsAHalfFinishedSetup(string provider, string from, string owner, string setting) =>
        new EmailOptionsValidator().Validate(null, new EmailOptions { Provider = provider, From = from, Owner = owner })
            .FailureMessage.Should().Contain(setting);

    [Test]
    public void AcceptsAFinishedSetupOrNone()
    {
        var validator = new EmailOptionsValidator();
        validator.Validate(null, new EmailOptions()).Succeeded.Should().BeTrue();
        validator.Validate(
                null,
                new EmailOptions { Provider = "Resend", From = "Airbase Bakery <hq@example.com>", Owner = "o@example.com" })
            .Succeeded.Should().BeTrue();
    }

    private static EmailMessage Message(string to) => new(to, "Rolls", "Text", "<p>Text</p>");

    private static List<EmailMessage> Messages(int count) =>
        Enumerable.Range(0, count).Select(i => Message($"fan{i}@example.com")).ToList();

    private static IEmailDelivery Delivery(FakeResend api)
    {
        var services = new ServiceCollection();
        services.AddResend(o => o.ApiToken = FakeResend.Key);
        services.ConfigureHttpClientDefaults(http => http.ConfigurePrimaryHttpMessageHandler(() => api));
        return new ResendEmailDelivery(
            services.BuildServiceProvider().GetRequiredService<IResend>(),
            Options.Create(new EmailOptions { From = "Airbase Bakery <hq@airbasebakery.com>" }),
            TimeProvider.System);
    }

    /// <summary>Answers each request with the next response, repeating the last one.</summary>
    private sealed class FakeResend(params (int Status, string Body)[] responses) : HttpMessageHandler
    {
        public const string Key = "re_secret_test_key";

        public sealed record Call(string Path, string Body, string? IdempotencyKey);

        public List<Call> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            (int status, string body) = responses[Math.Min(Calls.Count, responses.Length - 1)];
            Calls.Add(new Call(
                request.RequestUri!.AbsolutePath,
                await request.Content!.ReadAsStringAsync(cancellationToken),
                request.Headers.TryGetValues("Idempotency-Key", out IEnumerable<string>? keys) ? keys.Single() : null));
            var response = new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
            response.Headers.Add("Retry-After", "0");
            return response;
        }
    }
}
