using System.Net;
using System.Text.RegularExpressions;
using AirbaseBakery.Core.Data;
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

    private readonly SqliteConnection? connection;
    private readonly Dictionary<string, string?> settings;

    public StoreFactory(Dictionary<string, string?>? settings = null, string? databasePath = null)
    {
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath ?? ":memory:",
            Pooling = false
        }.ToString();
        connection = databasePath is null ? new SqliteConnection(connectionString) : null;
        this.settings = new Dictionary<string, string?>
        {
            // Web tests use local providers, even when the developer has configured real integrations.
            ["Database:Provider"] = "Sqlite",
            ["ConnectionStrings:Store"] = connectionString,
            ["KeyVault:Uri"] = null,
            ["DataProtection:BlobUri"] = null,
            ["Email:Provider"] = null,
            ["Images:Provider"] = "Local",
            ["Stripe:SecretKey"] = null,
            ["Stripe:WebhookSecret"] = null,
            ["Stripe:PublicOrigin"] = null,
            ["Stripe:PublishableKey"] = null,
            ["OwnerSeed:Email"] = OwnerEmail,
            ["OwnerSeed:Password"] = OwnerPassword,
            ["Maintenance:Enabled"] = "false",
            ["Contact:Email"] = null,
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

        if (connection is null)
        {
            return;
        }

        connection.Open();
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<StoreDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<StoreDbContext>>();
            services.AddDbContext<StoreDbContext>(options => options.UseSqlite(connection));
        });
    }

    public HttpClient CreateBrowser() =>
        CreateClient(
            new WebApplicationFactoryClientOptions
                { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });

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
            { { new StringContent(await client.TokenAsync(pagePath)), "__RequestVerificationToken" } };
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

    public static async Task SignInAsync(this HttpClient client, string email, string password)
    {
        HttpResponseMessage response = await client.PostFormAsync(
            "/Identity/Account/Login",
            new Dictionary<string, string> { ["Input.Email"] = email, ["Input.Password"] = password });
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, "sign-in should succeed");
    }

    public static Task SignInAsOwnerAsync(this HttpClient client) =>
        client.SignInAsync(StoreFactory.OwnerEmail, StoreFactory.OwnerPassword);

    public static async Task RegisterAsync(
        this HttpClient client,
        string email,
        string password = StoreFactory.CustomerPassword)
    {
        HttpResponseMessage response = await client.PostFormAsync(
            "/Identity/Account/Register",
            new Dictionary<string, string>
                { ["Input.Email"] = email, ["Input.Password"] = password, ["Input.ConfirmPassword"] = password });
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, "registration should succeed");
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