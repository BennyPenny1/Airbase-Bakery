using AirbaseBakery.Core;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Formatting.Compact;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddAzureKeyVault();

// Serilog behind ILogger<T>. Levels come from the "Serilog" configuration section. Development gets readable
// console output; other environments write one JSON object per event to stdout (App Service log stream / Azure Monitor).
builder.Services.AddSerilog((services, logger) =>
{
    logger.ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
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

builder.Services.AddDefaultIdentity<IdentityUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 10;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<StoreDbContext>();
builder.Services.AddAuthorizationBuilder().AddPolicy(Policies.Owner, policy => policy.RequireRole(Roles.Owner));

builder.Services.AddRazorPages();
builder.Services.AddResponseCompression();
builder.Services.AddSecurityRateLimiting();
builder.Services.ConfigureOptions<RazorPagesConfiguration>();
builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CartCookie>();
builder.Services.AddSingleton<IValidateOptions<BrandingOptions>, BrandingOptionsValidator>();
builder.Services.AddOptions<BrandingOptions>()
    .Bind(builder.Configuration.GetSection(BrandingOptions.Section))
    .ValidateOnStart();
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

// One structured event per request: method, path, status and timing only (no query string, headers or body).
app.UseSerilogRequestLogging();

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<MaintenanceMiddleware>();
app.UseAuthorization();

app.MapStaticAssets();
app.MapHealthChecks("/healthz");
app.MapControllers();
app.MapRazorPages().WithStaticAssets();

app.Run();

public partial class Program { }