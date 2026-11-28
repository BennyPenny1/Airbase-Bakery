using AirbaseBakery.Core.Cart;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Images;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace AirbaseBakery.Core;

public static class CoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers the backend: database, options, domain services and the default (local / SMTP) integrations.
    /// Hosts can replace <see cref="IImageStore"/> and <see cref="IEmailDelivery"/> afterwards (e.g. with Azure implementations).
    /// </summary>
    public static IServiceCollection AddAirbaseBakeryCore(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.Section));
        services.Configure<StripeOptions>(configuration.GetSection(StripeOptions.Section));
        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.Section));
        services.Configure<ImageStorageOptions>(configuration.GetSection(ImageStorageOptions.Section));
        services.Configure<OwnerSeedOptions>(configuration.GetSection(OwnerSeedOptions.Section));
        services.Configure<ContactOptions>(configuration.GetSection(ContactOptions.Section));

        services.AddStoreDatabase(configuration, environment);

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<StoreCalendar>();
        services.AddScoped<CartPricing>();
        services.AddScoped<PickupOrders>();
        services.AddScoped<OrderNotifications>();
        services.AddScoped<StripeWebhook>();
        services.AddHttpClient(StripeClients.HttpClientName);
        services.AddSingleton<StripeClients>();
        services.AddScoped<StripeCheckout>();
        services.AddScoped<OwnerSeeder>();
        services.AddScoped<DatabaseInitializer>();

        services.AddSingleton<ImageUploads>();
        var imageProvider = configuration[$"{ImageStorageOptions.Section}:{nameof(ImageStorageOptions.Provider)}"];
        if (string.Equals(imageProvider, ImageStorageOptions.AzureBlob, StringComparison.OrdinalIgnoreCase))
            services.TryAddSingleton<IImageStore, AzureBlobImageStore>();
        else
            services.TryAddSingleton<IImageStore, LocalImageStore>();

        var emailProvider = configuration[$"{EmailOptions.Section}:{nameof(EmailOptions.Provider)}"];
        if (string.Equals(emailProvider, EmailOptions.AzureCommunicationServices, StringComparison.OrdinalIgnoreCase))
            services.TryAddSingleton<IEmailDelivery, AcsEmailDelivery>();
        else if (string.Equals(emailProvider, EmailOptions.Smtp, StringComparison.OrdinalIgnoreCase))
            services.TryAddSingleton<IEmailDelivery, SmtpEmailDelivery>();
        else
            services.TryAddSingleton<IEmailDelivery, UnconfiguredEmailDelivery>();
        return services;
    }

    private static void AddStoreDatabase(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var provider = configuration[$"{DatabaseOptions.Section}:{nameof(DatabaseOptions.Provider)}"] ?? DatabaseOptions.Sqlite;
        var connectionString = configuration.GetConnectionString("Store");
        if (provider.Equals(DatabaseOptions.Sqlite, StringComparison.OrdinalIgnoreCase))
        {
            // Relative SQLite paths resolve against the content root, not the process working directory.
            var sqlite = new SqliteConnectionStringBuilder(connectionString ?? "Data Source=airbasebakery.db");
            if (!string.IsNullOrEmpty(sqlite.DataSource) && sqlite.DataSource != ":memory:" && !Path.IsPathRooted(sqlite.DataSource))
                sqlite.DataSource = Path.GetFullPath(sqlite.DataSource, environment.ContentRootPath);
            services.AddDbContext<StoreDbContext>(options => options.UseSqlite(sqlite.ToString()));
        }
        else if (provider.Equals(DatabaseOptions.SqlServer, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("ConnectionStrings:Store is required for SQL Server.");
            services.AddDbContext<SqlServerStoreDbContext>(options => options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));
            services.AddScoped<StoreDbContext>(sp => sp.GetRequiredService<SqlServerStoreDbContext>());
        }
        else throw new InvalidOperationException($"Unsupported database provider '{provider}'. Use {DatabaseOptions.Sqlite} or {DatabaseOptions.SqlServer}.");
    }

    public static bool UsesSqlite(this IConfiguration configuration) =>
        (configuration[$"{DatabaseOptions.Section}:{nameof(DatabaseOptions.Provider)}"] ?? DatabaseOptions.Sqlite)
            .Equals(DatabaseOptions.Sqlite, StringComparison.OrdinalIgnoreCase);
}
