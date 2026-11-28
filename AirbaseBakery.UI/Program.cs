using AirbaseBakery.Core;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Security;
using AirbaseBakery.UI.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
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
        logger.WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}");
    else
        logger.WriteTo.Console(new Serilog.Formatting.Compact.RenderedCompactJsonFormatter());
});

builder.Services.AddAirbaseBakeryCore(builder.Configuration, builder.Environment);
builder.AddSharedDataProtection();
// App Service terminates TLS at its front end; trust its X-Forwarded-* headers so HTTPS redirects and cookies work.
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddDefaultIdentity<IdentityUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.User.RequireUniqueEmail = true;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<StoreDbContext>();
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.Owner, policy => policy.RequireRole(Roles.Owner));

builder.Services.AddRazorPages(options => options.Conventions.AuthorizeFolder("/Owner", Policies.Owner));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CartCookie>();
builder.Services.Configure<BrandingOptions>(builder.Configuration.GetSection(BrandingOptions.Section));
builder.Services.Configure<PrivacyOptions>(builder.Configuration.GetSection(PrivacyOptions.Section));
builder.Services.AddTransient<Microsoft.AspNetCore.Identity.UI.Services.IEmailSender, IdentityEmailSender>();
builder.Services.AddHealthChecks().AddDbContextCheck<StoreDbContext>();

var app = builder.Build();

// Database: SQLite is migrated automatically in Development. Everywhere else migrations are an explicit
// deployment step (--migrate-database) so that multiple instances never race to change the schema.
var migrateOnly = args.Contains("--migrate-database");
if (migrateOnly || (app.Environment.IsDevelopment() && builder.Configuration.UsesSqlite()))
{
    using var scope = app.Services.CreateScope();
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    try
    {
        await initializer.MigrateAsync();
    }
    catch (Exception ex)
    {
        app.Logger.LogCritical(ex, "Database migration failed. The application will not start until migrations succeed; check the connection string and restore from backup if the schema is partially updated.");
        Environment.ExitCode = 1;
        return;
    }
}
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().SeedAsync();
if (migrateOnly) return;

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/Error", "?code={0}");
app.UseHttpsRedirection();

// One structured event per request: method, path, status and timing only (no query string, headers or body).
app.UseSerilogRequestLogging();

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapHealthChecks("/healthz");
app.MapMedia();
app.MapStripeWebhook();
app.MapRazorPages().WithStaticAssets();

app.Run();

public partial class Program { }
