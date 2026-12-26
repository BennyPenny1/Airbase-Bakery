using System.Net;
using System.Text.Json;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AirbaseBakery.Tests.TestSupport;

/// <summary>Answers in place of the AI services, in the shape each of them uses, and keeps what was asked.</summary>
public sealed class FakeAi : HttpMessageHandler, IHttpClientFactory
{
    public const string Key = "test-ai-key-123";

    /// <summary>What the AI says.</summary>
    public string Answer { get; set; } = """{"ok":true}""";

    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

    /// <summary>False cuts the answer off.</summary>
    public bool Finishes { get; set; } = true;

    public int Asked { get; private set; }
    public Uri? Address { get; private set; }
    public string Headers { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;

    public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

    /// <summary>The app's AI helper, with this in place of the network.</summary>
    public AiHelper Helper(IServiceScope scope) => new(
        scope.ServiceProvider.GetRequiredService<StoreDbContext>(),
        scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>(),
        this,
        NullLogger<AiHelper>.Instance);

    /// <summary>The same, already turned on for Claude.</summary>
    public async Task<AiHelper> TurnedOnAsync(IServiceScope scope)
    {
        AiHelper helper = Helper(scope);
        await helper.SaveAsync(AiProviders.Claude, null, null, Key);
        return helper;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Asked++;
        Address = request.RequestUri;
        Headers = request.Headers.ToString();
        Body = await request.Content!.ReadAsStringAsync(cancellationToken);
        string body = Status != HttpStatusCode.OK
            ? """{"type":"error","error":{"type":"test_error","message":"No."}}"""
            : request.RequestUri!.Host == "api.anthropic.com" ? ClaudeAnswer() : OpenAiAnswer();
        return new HttpResponseMessage(Status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
    }

    private string ClaudeAnswer() => JsonSerializer.Serialize(new
    {
        id = "msg_test", type = "message", role = "assistant", model = "test",
        content = new[] { new { type = "text", text = Answer, citations = (object?)null } },
        stop_reason = Finishes ? "end_turn" : "max_tokens", stop_sequence = (string?)null,
        usage = new { input_tokens = 1, output_tokens = 1, cache_creation_input_tokens = 0, cache_read_input_tokens = 0 }
    });

    private string OpenAiAnswer() => JsonSerializer.Serialize(new
    {
        id = "test", @object = "chat.completion", created = 1, model = "test",
        choices = new[] { new { index = 0, message = new { role = "assistant", content = Answer }, finish_reason = Finishes ? "stop" : "length" } },
        usage = new { prompt_tokens = 1, completion_tokens = 1, total_tokens = 2 }
    });
}
