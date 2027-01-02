using AirbaseBakery.Core;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Formatting.Compact;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
// Built-in lowest-priority defaults so appsettings.json stays free of hardcoded business settings while
// any appsettings/environment/test overrides work with standard ASP.NET Core configuration semantics.
builder.Configuration.Sources.Insert(0, new MemoryConfigurationSource
{
    InitialData = new Dictionary<string, string?>
    {
        ["Store:TimeZoneId"] = "Europe/London",
        ["Store:Location:ShortName"] = "St. Edmund, UK",
        ["Store:Channels:0:Name"] = "Facebook",
        ["Store:Channels:0:Label"] = "Message me on Facebook",
        ["Store:Channels:0:Url"] = "https://www.facebook.com/p/Airbase-Bakery-61594986096476/",
        ["Store:Channels:1:Name"] = "Email",
        ["Store:Channels:1:Label"] = "Email me",
        ["Store:Channels:1:Url"] = "hq@airbasebakery.com",
        ["Privacy:LastUpdated"] = "2026-11-28",
        // A new live site stays closed until the owner opens it in Settings.
        ["Maintenance:Enabled"] = builder.Environment.IsProduction() ? "true" : "false",
        ["Maintenance:BackDate"] = "2026-12-25T00:00:00Z"
    }
});
builder.AddAzureKeyVault();

// Serilog behind ILogger<T>. Levels come from the "Serilog" configuration section. Development gets readable
// console output; other environments write one JSON object per event to stdout (App Service log stream / Azure Monitor).
builder.Services.AddSerilog((services, logger) =>
{
    logger.ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .Enrich.With<PrivateLinks.HideInLogs>()
        .Enrich.WithProperty("Application", "AirbaseBakery");
    if (builder.Environment.IsDevelopment())
    {
        logger.WriteTo.Console(
            outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}");
    }
    else
    {
        logger.WriteTo.Console(new RenderedCompactJsonFormatter());
    }
});

builder.Services.AddAirbaseBakeryCore(builder.Configuration, builder.Environment);
builder.AddSharedDataProtection();
// App Service terminates TLS at its front end; trust its X-Forwarded-* headers so HTTPS redirects and cookies work.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

if (!builder.Environment.IsDevelopment())
{
    // Behind App Service the app can't see which port is the secure one, and would answer http:// with an error.
    builder.Services.AddHttpsRedirection(options => options.HttpsPort = 443);
}

builder.Services.AddDefaultIdentity<IdentityUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false; // they can order right away; EmailConfirmations says what waits
        options.User.RequireUniqueEmail = true;
        options.User.AllowedUserNameCharacters = string.Empty; // any: the email is the username, and josé@ is a real address
        options.Password.RequiredLength = 10;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<StoreDbContext>()
    .AddErrorDescriber<PlainIdentityErrors>();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Events.OnSigningOut = context =>
        AirbaseBakery.UI.Controllers.PushController.ForgetThisDeviceAsync(context.HttpContext, context.HttpContext.User);
});
builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);
// Changing a password or turning on two-step sign-in signs other devices out within five minutes.
builder.Services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(5));
builder.Services.AddAuthorizationBuilder().AddPolicy(Policies.Owner, policy => policy.RequireRole(Roles.Owner));

builder.Services.AddRazorPages().AddMvcOptions(options => options.ModelBinderProviders.Insert(0, new CheckboxBinder.Provider()));
// Safe over HTTPS here: the form tokens on each page are different every time, so sizes don't give them away.
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);
builder.Services.AddSecurityRateLimiting();
builder.Services.ConfigureOptions<RazorPagesConfiguration>();
builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CartCookie>();
builder.Services.AddScoped<AirbaseBakery.UI.Pages.Owner.BakeRecipes>();
builder.Services.AddScoped<AlertSignups>();
builder.Services.AddScoped<EmailConfirmations>();
builder.Services.AddScoped<QuoteForm>();
builder.Services.AddScoped<AlertsPrompt>();
builder.Services.AddScoped<GuestCustomer>();
builder.Services.AddScoped<LiveCartService>();
builder.Services.AddScoped<CartOffers>();
builder.Services.AddScoped<Attention>();
builder.Services.AddScoped<PickupRuns>();
builder.Services.AddOptions<BrandingOptions>()
    .Bind(builder.Configuration.GetSection(BrandingOptions.Section));
builder.Services.AddSingleton<IValidateOptions<PrivacyOptions>, PrivacyOptionsValidator>();
builder.Services.AddOptions<PrivacyOptions>()
    .Bind(builder.Configuration.GetSection(PrivacyOptions.Section))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<MaintenanceOptions>, MaintenanceOptionsValidator>();
builder.Services.AddOptions<MaintenanceOptions>()
    .Bind(builder.Configuration.GetSection(MaintenanceOptions.Section))
    .ValidateOnStart();
builder.Services.AddTransient<IEmailSender, IdentityEmailSender>();
builder.Services.AddHealthChecks().AddDbContextCheck<StoreDbContext>();

builder.Services.AddScoped<SiteCopyReader>();
builder.Services.AddScoped<SiteThemeReader>();
builder.Services.AddScoped<StorefrontSeasonReader>();
builder.Services.AddScoped<MainPromoReader>();

WebApplication app = builder.Build();

// Database: SQLite is migrated automatically in Development. Everywhere else migrations are an explicit
// deployment step (--migrate-database) so that multiple instances never race to change the schema.
bool migrateOnly = args.Contains("--migrate-database");
if (migrateOnly || app.Environment.IsDevelopment() && builder.Configuration.UsesSqlite(app.Environment))
{
    using IServiceScope scope = app.Services.CreateScope();
    DatabaseInitializer initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    try
    {
        await initializer.MigrateAsync();
    }
    catch (Exception ex)
    {
        app.Logger.LogCritical(
            ex,
            "Database migration failed. The application will not start until migrations succeed; check the connection string and restore from backup if the schema is partially updated");
        Environment.ExitCode = 1;
        return;
    }
}

if (migrateOnly)
{
    return;
}

using (IServiceScope scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().SeedAsync();
}

app.UseForwardedHeaders();
app.UseSecurityHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/Error", "?code={0}");
app.UseHttpsRedirection();
app.UseResponseCompression();

// One structured event per request: method, path, status and timing only (no query string, headers, body or private link codes).
app.UseSerilogRequestLogging(options =>
{
    options.GetMessageTemplateProperties = PrivateLinks.LogProperties;
    // The closed sign answers 503 on purpose, so it isn't an error.
    options.GetLevel = (context, _, error) =>
        error is not null || context.Response.StatusCode >= 500 && !context.Request.Path.StartsWithSegments("/Maintenance")
            ? Serilog.Events.LogEventLevel.Error
            : Serilog.Events.LogEventLevel.Information;
});

// Pages answer anything but these with an error.
app.Use((context, next) =>
{
    string method = context.Request.Method;
    if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsPost(method))
    {
        return next(context);
    }

    context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
    context.Response.Headers.Allow = "GET, HEAD, POST";
    return context.Response.CompleteAsync();
});

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<MaintenanceMiddleware>();
// After maintenance, so the owner can look around as a customer while the site is closed.
app.UseMiddleware<CustomerViewMiddleware>();
app.UseMiddleware<AdminModeMiddleware>();
app.UseAuthorization();

app.MapStaticAssets();
app.MapHealthChecks("/healthz");
app.MapControllers();
app.MapRazorPages().WithStaticAssets();

app.Run();

public partial class Program { }