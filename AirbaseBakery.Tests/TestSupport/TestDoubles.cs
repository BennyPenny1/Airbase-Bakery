using System.Text.Json;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Stripe;

namespace AirbaseBakery.Tests.TestSupport;

/// <summary>A clock the test controls.</summary>
public sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>A fully migrated, private in-memory SQLite database for tests that exercise services directly.</summary>
public sealed class InMemoryStore : IAsyncDisposable
{
    private readonly SqliteConnection connection;

    private InMemoryStore(SqliteConnection connection, StoreDbContext db)
    {
        this.connection = connection;
        Db = db;
    }

    public StoreDbContext Db { get; }

    public static async Task<InMemoryStore> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new StoreDbContext(new DbContextOptionsBuilder<StoreDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        return new InMemoryStore(connection, db);
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await connection.DisposeAsync();
    }
}

/// <summary>An email sender that records messages, or fails on demand.</summary>
public sealed class FakeEmail : IEmailDelivery
{
    public List<EmailMessage> Sent { get; } = [];
    public bool Fail { get; set; }

    /// <summary>Addresses nothing can be delivered to.</summary>
    public HashSet<string> Refuse { get; } = [];

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        if (Fail || Refuse.Contains(message.To))
        {
            throw new InvalidOperationException("SMTP down");
        }

        Sent.Add(message);
        return Task.CompletedTask;
    }
}

/// <summary>Builds Stripe webhook payloads.</summary>
public static class StripePayloads
{
    public static string PaymentIntentEvent(
        string eventId,
        string type,
        string intentId,
        int amount = 0,
        string currency = "usd",
        int? orderIdMetadata = null)
    {
        var intent = new Dictionary<string, object?>
        {
            ["object"] = "payment_intent", ["id"] = intentId, ["amount"] = amount, ["amount_received"] = amount,
            ["currency"] = currency,
        };
        if (orderIdMetadata is { } orderId)
        {
            intent["metadata"] = new Dictionary<string, string> { ["order_id"] = orderId.ToString(), };
        }

        return Envelope(eventId, type, intent);
    }


    public static string RefundEvent(string eventId, string intentId, int amount) =>
        Envelope(eventId, "charge.refunded", new Dictionary<string, object?>
        {
            ["object"] = "charge", ["id"] = "ch_" + intentId, ["payment_intent"] = intentId,
            ["amount_refunded"] = amount, ["refunded"] = true
        });

    public static string DisputeEvent(string eventId, string type, string intentId, int amount, string status) =>
        Envelope(eventId, type, new Dictionary<string, object?>
        {
            ["object"] = "dispute", ["id"] = "dp_" + intentId, ["payment_intent"] = intentId, ["amount"] = amount, ["status"] = status
        });

    /// <summary>Parses a payload without verifying a signature, as the webhook service does after verification.</summary>
    public static Event Parse(string payload) => EventUtility.ParseEvent(payload, false);

    private static string Envelope(string eventId, string type, Dictionary<string, object?> obj) =>
        JsonSerializer.Serialize(
            new Dictionary<string, object?>
            {
                ["id"] = eventId, ["type"] = type, ["object"] = "event",
                ["data"] = new Dictionary<string, object?> { ["object"] = obj, },
            });
}
