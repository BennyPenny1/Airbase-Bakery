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
using Resend;

namespace AirbaseBakery.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the backend: database, options, domain services and the default (local / SMTP) integrations.
    /// Hosts can replace <see cref="IImageStore"/> and <see cref="IEmailDelivery"/> afterwards (e.g. with Azure implementations).
    /// </summary>
    public static IServiceCollection AddAirbaseBakeryCore(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.Configure<DatabaseOptions>(configuration.GetSection(DatabaseOptions.Section));
        services.Configure<StripeOptions>(configuration.GetSection(StripeOptions.Section));
        services.Configure<MapsOptions>(configuration.GetSection(MapsOptions.Section));
        services.Configure<PushOptions>(configuration.GetSection(PushOptions.Section));
        services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>();
        services.AddOptions<EmailOptions>()
            .Bind(configuration.GetSection(EmailOptions.Section))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ImageStorageOptions>, ImageStorageOptionsValidator>();
        services.AddOptions<ImageStorageOptions>()
            .Bind(configuration.GetSection(ImageStorageOptions.Section))
            .ValidateOnStart();
        OptionsBuilder<OwnerSeedOptions> ownerSeedOptions = services.AddOptions<OwnerSeedOptions>()
            .Bind(configuration.GetSection(OwnerSeedOptions.Section));
        if (environment.IsDevelopment())
        {
            services.AddSingleton<IValidateOptions<OwnerSeedOptions>, OwnerSeedOptionsValidator>();
            ownerSeedOptions.ValidateOnStart();
        }

        services.AddSingleton<IValidateOptions<StoreOptions>, StoreOptionsValidator>();
        services.AddOptions<StoreOptions>()
            .Bind(configuration.GetSection(StoreOptions.Section))
            .ValidateOnStart();

        services.AddStoreDatabase(configuration, environment);

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<StoreConfigReader>();
        services.AddScoped<StoreCalendar>();
        services.AddScoped<SeasonalTheme>();
        services.AddScoped<CalendarFeed>();
        services.AddScoped<PickupScheduleService>();
        services.AddScoped<ShopStatus>();
        services.AddScoped<CheckoutHolds>();
        services.AddScoped<SeasonArchive>();
        services.AddScoped<PickupBroadcastService>();
        services.AddScoped<CartPricing>();
        services.AddScoped<Promotions>();
        services.AddScoped<PickupOrders>();
        services.AddScoped<Loyalty>();
        services.AddScoped<OrderConfirmationService>();
        services.AddScoped<OrderCustomers>();
        services.AddScoped<PickupPlaces>();
        services.AddScoped<Conversations>();
        services.AddScoped<AccountData>();
        services.AddScoped<CustomRequestExpiry>();
        services.AddScoped<EmailBrand>();
        services.AddScoped<EmailSamples>();
        services.AddScoped<OrderNotifications>();
        services.AddScoped<PromoMailing>();
        services.AddScoped<SeasonMessages>();
        services.AddScoped<DateAnnouncements>();
        services.AddScoped<PickupReminders>();
        services.AddScoped<OrderProgress>();
        services.AddScoped<StripeRefunds>();
        services.AddScoped<StripeWebhook>();
        services.AddHostedService<StoreTimer>();
        services.AddHostedService<CheckoutHoldTimer>();
        services.AddHttpClient(StripeClients.HttpClientName);
        services.AddSingleton<StripeClients>();
        services.AddHttpClient(AddressSearch.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(5));
        services.AddScoped<AddressSearch>();
        services.AddHttpClient(AiHelper.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(90))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddScoped<AiHelper>();
        services.AddScoped<RecipeReader>();
        services.AddScoped<Pantry>();
        services.AddScoped<RecipeCleanup>();
        services.AddScoped<RecipeSplitter>();
        services.AddHttpClient(PhoneNotices.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(5))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddScoped<PhoneNotices>();
        services.AddScoped<PhoneOffer>();
        services.AddScoped<StripePaymentIntents>();
        services.AddScoped<OwnerSeeder>();
        services.AddScoped<DatabaseInitializer>();

        services.AddSingleton<ImageUploads>();
        string? imageProvider = configuration[$"{ImageStorageOptions.Section}:{nameof(ImageStorageOptions.Provider)}"];
        if (string.Equals(imageProvider, ImageStorageOptions.AzureBlob, StringComparison.OrdinalIgnoreCase))
        {
            services.TryAddSingleton<IImageStore, AzureBlobImageStore>();
        }
        else
        {
            services.TryAddSingleton<IImageStore, LocalImageStore>();
        }

        string? emailProvider = configuration[$"{EmailOptions.Section}:{nameof(EmailOptions.Provider)}"];

        if (string.Equals(emailProvider, EmailOptions.Resend, StringComparison.OrdinalIgnoreCase))
        {
            string? apiKey = configuration["Email:Resend:ApiKey"] ?? configuration["Email:ApiKey"];
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("Email:Resend:ApiKey is not configured.");
            }

            services.AddResend(options => { options.ApiToken = apiKey.Trim(); });

            services.TryAddScoped<IEmailDelivery, ResendEmailDelivery>();
        }
        else if (string.Equals(emailProvider, EmailOptions.Smtp, StringComparison.OrdinalIgnoreCase))
        {
            services.TryAddScoped<IEmailDelivery, SmtpEmailDelivery>();
        }
        else
        {
            services.TryAddSingleton<IEmailDelivery, UnconfiguredEmailDelivery>();
        }

        return services;
    }

    private static void AddStoreDatabase(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        string provider = ResolveProvider(configuration, environment);
        string? connectionString = configuration.GetConnectionString("Store");

        if (provider.Equals(DatabaseOptions.Sqlite, StringComparison.OrdinalIgnoreCase))
        {
            // Relative SQLite paths resolve against the content root, not the process working directory.
            var sqlite = new SqliteConnectionStringBuilder(connectionString ?? "Data Source=airbasebakery.db");
            if (!string.IsNullOrEmpty(sqlite.DataSource) &&
                sqlite.DataSource != ":memory:" &&
                !Path.IsPathRooted(sqlite.DataSource))
            {
                sqlite.DataSource = Path.GetFullPath(sqlite.DataSource, environment.ContentRootPath);
            }

            services.AddDbContext<StoreDbContext>(options => options.UseSqlite(sqlite.ToString()));
        }
        else if (provider.Equals(DatabaseOptions.SqlServer, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException("ConnectionStrings:Store is required for SQL Server.");
            }

            services.AddDbContext<SqlServerStoreDbContext>(options =>
                options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));
            services.AddScoped<StoreDbContext>(sp => sp.GetRequiredService<SqlServerStoreDbContext>());
        }
        else
        {
            throw new InvalidOperationException(
                $"Unsupported database provider '{provider}'. Use {DatabaseOptions.Sqlite} or {DatabaseOptions.SqlServer}.");
        }
    }

    public static bool UsesSqlite(this IConfiguration configuration, IHostEnvironment environment) =>
        ResolveProvider(configuration, environment).Equals(DatabaseOptions.Sqlite, StringComparison.OrdinalIgnoreCase);

    private static string ResolveProvider(IConfiguration configuration, IHostEnvironment environment) =>
        configuration[$"{DatabaseOptions.Section}:{nameof(DatabaseOptions.Provider)}"] ??
        (environment.IsDevelopment() ? DatabaseOptions.Sqlite : DatabaseOptions.SqlServer);
}