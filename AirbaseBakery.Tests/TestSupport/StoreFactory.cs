using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;

namespace AirbaseBakery.Tests.TestSupport;

/// <summary>
/// Runs the real application against a private SQLite database, in memory by default. The app migrates its schema
/// and seeds the owner
/// (<see cref="OwnerEmail"/> / <see cref="OwnerPassword"/>) at startup, exactly as in Development.
/// </summary>
public sealed class StoreFactory : WebApplicationFactory<Program>
{
    public const string OwnerEmail = "owner@example.com";
    public const string OwnerPassword = "OwnerPassword123!";
    public const string CustomerPassword = "Customer123!";

    /// <summary>
    /// An empty store with every migration applied, copied for each test because applying them is slow. The app still
    /// looks for missing ones when it starts, and tests with a database file apply them all.
    /// </summary>
    private static readonly Lazy<SqliteConnection> Migrated = new(() =>
    {
        var empty = new SqliteConnection("Data Source=:memory:");
        empty.Open();
        using var db = new StoreDbContext(new DbContextOptionsBuilder<StoreDbContext>().UseSqlite(empty).Options);
        db.Database.Migrate();
        return empty;
    });

    private readonly SqliteConnection? connection;
    private readonly Dictionary<string, string?> settings;
    private readonly HttpMessageHandler? stripeHandler;
    private readonly IEmailDelivery? emailDelivery;
    private readonly TimeProvider? clock;
    private readonly FakePhones? phones;
    private readonly FakeAi? ai;

    /// <param name="settings">Configuration overrides; a null value clears the setting.</param>
    /// <param name="databasePath">A SQLite file to use instead of the default in-memory database.</param>
    /// <param name="stripeHandler">Replaces the network handler behind the app's Stripe client, e.g. <see cref="FakeStripe"/>.</param>
    /// <param name="emailDelivery">Replaces the app's email sender, e.g. <see cref="FakeEmail"/>.</param>
    /// <param name="clock">Replaces the app's clock, e.g. <see cref="TestClock"/>.</param>
    /// <param name="phones">Receives notifications in place of the browsers' own services. Needs its settings too.</param>
    /// <param name="ai">Answers in place of the AI services. Turn it on with <see cref="FakeAi.TurnedOnAsync"/>.</param>
    public StoreFactory(
        Dictionary<string, string?>? settings = null,
        string? databasePath = null,
        HttpMessageHandler? stripeHandler = null,
        IEmailDelivery? emailDelivery = null,
        TimeProvider? clock = null,
        FakePhones? phones = null,
        FakeAi? ai = null)
    {
        this.ai = ai;
        this.phones = phones;
        this.clock = clock;
        this.stripeHandler = stripeHandler;
        this.emailDelivery = emailDelivery;
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath ?? ":memory:",
            Pooling = false
        }.ToString();
        connection = databasePath is null ? new SqliteConnection(connectionString) : null;
        this.settings = new Dictionary<string, string?>
        {
            // Web tests use local providers, even when the developer has configured real integrations. Every private setting is
            // blanked here, so a test that needs one has to say so, and passes or fails the same on every computer.
            ["Database:Provider"] = "Sqlite",
            ["ConnectionStrings:Store"] = connectionString,
            ["KeyVault:Uri"] = null,
            ["DataProtection:BlobUri"] = null,
            ["Email:Provider"] = null,
            ["Email:Owner"] = null,
            ["Email:From"] = null,
            ["Email:Resend:ApiKey"] = null,
            ["Images:Provider"] = "Local",
            ["Maps:Key"] = null,
            ["Push:PublicKey"] = null,
            ["Push:PrivateKey"] = null,
            ["Stripe:SecretKey"] = null,
            ["Stripe:WebhookSecret"] = null,
            ["Stripe:PublicOrigin"] = null,
            ["Stripe:PublishableKey"] = null,
            ["OwnerSeed:Email"] = OwnerEmail,
            ["OwnerSeed:Password"] = OwnerPassword,
            ["Maintenance:Enabled"] = "false",
            ["Images:LocalDirectory"] = Path.Combine(
                Path.GetTempPath(),
                "airbase-test-images",
                Guid.NewGuid().ToString("N"))
        };
        foreach ((string key, string? value) in settings ?? [])
        {
            this.settings[key] = value;
        }
    }

    public string ImageDirectory => settings["Images:LocalDirectory"]!;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        foreach ((string key, string? value) in settings)
        {
            builder.UseSetting(key, value ?? string.Empty);
        }

        if (connection is not null)
        {
            connection.Open();
            lock (Migrated)
            {
                Migrated.Value.BackupDatabase(connection);
            }
        }

        builder.ConfigureServices(services =>
        {
            if (connection is not null)
            {
                services.RemoveAll<DbContextOptions<StoreDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<StoreDbContext>>();
                services.AddDbContext<StoreDbContext>(options => options.UseSqlite(connection));
            }

            if (emailDelivery is not null)
            {
                services.RemoveAll<IEmailDelivery>();
                services.AddSingleton(emailDelivery);
            }

            if (clock is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(clock);
            }

            if (phones is not null)
            {
                services.AddHttpClient(PhoneNotices.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => phones);
            }

            if (ai is not null)
            {
                services.AddHttpClient(AiHelper.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => ai);
            }

            if (stripeHandler is not null)
            {
                services.AddHttpClient(StripeClients.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => stripeHandler);
            }
        });
    }

    public HttpClient CreateBrowser()
    {
        HttpClient browser = CreateClient(
            new WebApplicationFactoryClientOptions
                { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost"), });
        Shops.Add(browser, this);
        return browser;
    }

    /// <summary>Which shop a browser is for, so registering can confirm the address too.</summary>
    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HttpClient, StoreFactory> Shops = [];

    /// <summary>A browser already signed in as the seeded owner.</summary>
    public async Task<HttpClient> CreateOwnerBrowserAsync()
    {
        HttpClient client = CreateBrowser();
        await client.SignInAsOwnerAsync();
        return client;
    }

    /// <summary>A browser signed in to a new customer account, with its own address unless one is given.</summary>
    public async Task<HttpClient> CreateCustomerBrowserAsync(string? email = null)
    {
        HttpClient client = CreateBrowser();
        await client.RegisterAsync(email ?? $"{Guid.NewGuid():N}@example.com");
        return client;
    }

    /// <summary>A signed-in customer who already gets pickup alerts, so the homepage shows them a review instead.</summary>
    public async Task<HttpClient> CreateAlertedCustomerBrowserAsync()
    {
        string email = $"{Guid.NewGuid():N}@example.com";
        HttpClient client = await CreateCustomerBrowserAsync(email);
        await WithDbAsync(async db =>
        {
            await db.PickupSubscribers.Where(s => s.Email == email).ExecuteDeleteAsync();
            db.PickupSubscribers.Add(new PickupSubscriber { Email = email, IsSubscribed = true, UnsubscribeToken = Guid.NewGuid().ToString("N") });
            await db.SaveChangesAsync();
        });
        return client;
    }

    /// <summary>As if they pressed the button behind the link in their email. That email is then out of the way.</summary>
    public async Task ConfirmEmailAsync(string email)
    {
        using IServiceScope scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Microsoft.AspNetCore.Identity.IdentityUser>>();
        var user = (await users.FindByEmailAsync(email))!;
        (await scope.ServiceProvider.GetRequiredService<AirbaseBakery.Core.Services.AccountData>()
            .ConfirmEmailAsync(user, await users.GenerateEmailConfirmationTokenAsync(user))).Succeeded.Should().BeTrue();
        (emailDelivery as FakeEmail)?.Sent.RemoveAll(m => m.To == email && m.Subject.EndsWith(AirbaseBakery.Core.Services.CustomerEmails.ConfirmEmailSubject));
    }

    /// <summary>Runs <paramref name="action"/> against the app's database in its own scope.</summary>
    public async Task WithDbAsync(Func<StoreDbContext, Task> action)
    {
        _ = Services; // ensure the host (and therefore migrations) has started
        using IServiceScope scope = Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<StoreDbContext>());
    }

    public async Task<T> QueryDbAsync<T>(Func<StoreDbContext, Task<T>> query)
    {
        _ = Services;
        using IServiceScope scope = Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<StoreDbContext>());
    }

    /// <summary>The open pickup date seeded products go on; also what <c>CheckoutAsync</c> orders for.</summary>
    public static readonly DateOnly OpenPickupDate = new(2099, 1, 1);

    /// <summary>Adds a product to the catalog and to <see cref="OpenPickupDate"/>'s lineup, and returns its id.</summary>
    public async Task<int> SeedProductAsync(
        string name = "Classic roll",
        int priceCents = 425,
        bool isAvailable = true,
        int minimumQuantity = 1,
        bool schedule = true,
        bool hasPhotos = true,
        int quantityStep = 1)
    {
        int id = 0;
        await WithDbAsync(async db =>
        {
            var product = new Product
            {
                Name = name, PriceCents = priceCents, IsAvailable = isAvailable, MinimumQuantity = minimumQuantity, QuantityStep = quantityStep,
                ImagePath = hasPhotos ? "roll.png" : null, TopDownImagePath = hasPhotos ? "above.png" : null,
            };
            db.Products.Add(product);
            if (schedule)
            {
                PickupDay? day = await db.PickupDays.SingleOrDefaultAsync(d => d.Date == OpenPickupDate);
                if (day is null)
                {
                    day = new PickupDay { Date = OpenPickupDate, IsPublished = true, Location = "Front gate", Instructions = "Look for the blue car." };
                    db.PickupDays.Add(day);
                }

                day.Items.Add(new PickupDayItem { Product = product, });
            }

            await db.SaveChangesAsync();
            id = product.Id;
        });
        return id;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
        {
            return;
        }

        connection?.Dispose();
        if (Directory.Exists(ImageDirectory))
        {
            Directory.Delete(ImageDirectory, true);
        }
    }
}

/// <summary>Browser-like helpers: forms are always posted with the antiforgery token from a real GET.</summary>
public static partial class Browser
{
    public static async Task<string> TokenAsync(this HttpClient client, string pagePath)
    {
        string page = await client.GetStringAsync(pagePath);
        Match match = TokenPattern().Match(page);
        match.Success.Should().BeTrue($"{pagePath} should render a form with an antiforgery token");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    /// <summary>GETs <paramref name="pagePath"/> for a token, then POSTs <paramref name="fields"/> to <paramref name="postPath"/> (defaults to the same page).</summary>
    public static async Task<HttpResponseMessage> PostFormAsync(
        this HttpClient client,
        string pagePath,
        Dictionary<string, string> fields,
        string? postPath = null)
    {
        fields["__RequestVerificationToken"] = await client.TokenAsync(pagePath);
        return await client.PostAsync(postPath ?? pagePath, new FormUrlEncodedContent(fields));
    }

    public static async Task<HttpResponseMessage> PostMultipartAsync(
        this HttpClient client,
        string pagePath,
        Dictionary<string, string> fields,
        (string Name, byte[] Content, string FileName)? file,
        string? postPath = null)
    {
        var content = new MultipartFormDataContent
            { { new StringContent(await client.TokenAsync(pagePath)), "__RequestVerificationToken" }, };
        foreach ((string key, string value) in fields)
        {
            content.Add(new StringContent(value), key);
        }

        if (file is { } f)
        {
            content.Add(new ByteArrayContent(f.Content), f.Name, f.FileName);
        }

        return await client.PostAsync(postPath ?? pagePath, content);
    }

    /// <summary>POSTs a handler that takes no fields, with an antiforgery token fetched from <paramref name="pagePath"/>.</summary>
    public static Task<HttpResponseMessage> PostEmptyFormAsync(
        this HttpClient client,
        string pagePath,
        string postPath) =>
        client.PostFormAsync(pagePath, new Dictionary<string, string>(), postPath);

    public static Task<HttpResponseMessage> AddToCartAsync(this HttpClient client, int productId, int quantity) =>
        client.PostFormAsync(
            "/Catalog",
            new Dictionary<string, string>
            {
                ["productId"] = productId.ToString(), ["quantity"] = quantity.ToString(), ["returnUrl"] = "/Catalog",
            },
            "/Cart?handler=Add");

    /// <summary>Submits the cart's checkout form for a pickup date well beyond any notice period.</summary>
    public static Task<HttpResponseMessage> CheckoutAsync(this HttpClient client, string pickupDate = "2099-01-01") =>
        client.PostFormAsync(
            "/Cart",
            new Dictionary<string, string> { ["PickupDate"] = pickupDate, },
            "/Cart?handler=Checkout");

    public static async Task SignInAsync(this HttpClient client, string email, string password)
    {
        HttpResponseMessage response = await client.PostFormAsync(
            "/Identity/Account/Login",
            new Dictionary<string, string> { ["Input.Email"] = email, ["Input.Password"] = password, });
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, "sign-in should succeed");
    }

    public static Task SignInAsOwnerAsync(this HttpClient client) =>
        client.SignInAsync(StoreFactory.OwnerEmail, StoreFactory.OwnerPassword);

    /// <param name="confirm">Whether they also confirm their email, as customers should. Only for a browser from <see cref="StoreFactory.CreateBrowser"/>.</param>
    public static async Task RegisterAsync(
        this HttpClient client,
        string email,
        string password = StoreFactory.CustomerPassword,
        string? fullName = null,
        bool confirm = true)
    {
        string resolvedName = fullName ?? email.Split('@')[0];
        HttpResponseMessage response = await client.PostFormAsync(
            "/Identity/Account/Register",
            new Dictionary<string, string>
            {
                ["Input.FullName"] = resolvedName,
                ["Input.Email"] = email,
                ["Input.Password"] = password,
                ["Input.ConfirmPassword"] = password,
            });
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, "registration should succeed");
        if (confirm && StoreFactory.Shops.TryGetValue(client, out StoreFactory? shop))
        {
            await shop.ConfirmEmailAsync(email);
        }
    }

    /// <summary>The closed sign's page. It answers "closed for now", not OK.</summary>
    public static async Task<string> ReadClosedSignAsync(this HttpClient client)
    {
        using HttpResponseMessage sign = await client.GetAsync("/Maintenance");
        sign.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        return await sign.Content.ReadAsStringAsync();
    }

    public static string? Location(this HttpResponseMessage response) => response.Headers.Location?.ToString();

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();
}

public static class TestIcons
{
    public static async Task<byte[]> PngAsync(int width = 4, int height = 3)
    {
        using var bitmap = new SKBitmap(width, height);
        using SKData data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return await Task.FromResult(data.ToArray());
    }
}