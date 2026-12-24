using AirbaseBakery.Core.Options;
using AirbaseBakery.Core.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Microsoft.Extensions.Hosting;

namespace AirbaseBakery.Core.Data;

public enum OwnerSeedResult
{
    AlreadyExists,
    NotConfigured,
    Updated,
    Created,
    Refused
}

/// <summary>
/// Ensures the bakery owner account exists. Runs at startup and is idempotent:
/// once any account holds the Owner role nothing happens. Credentials come from configuration
/// ("OwnerSeed:Email"/"OwnerSeed:Password"; Key Vault or app settings in production).
/// An existing customer account with the same email is never promoted, so registering first cannot hijack ownership.
/// </summary>
public class OwnerSeeder(
    StoreDbContext db,
    UserManager<IdentityUser> users,
    RoleManager<IdentityRole> roles,
    IOptions<OwnerSeedOptions> options,
    IHostEnvironment environment,
    ILogger<OwnerSeeder> logger)
{
    public async Task<OwnerSeedResult> SeedAsync(CancellationToken cancellationToken = default)
    {
        (string? email, string? password) = (options.Value.Email?.Trim(), options.Value.Password);
        if (await roles.RoleExistsAsync(Roles.Owner) &&
            await users.GetUsersInRoleAsync(Roles.Owner) is [var owner, ..,])
        {
            return environment.IsDevelopment() &&
                   options.Value.SyncExistingOwner &&
                   !string.IsNullOrWhiteSpace(email) &&
                   !string.IsNullOrWhiteSpace(password)
                ? await SyncAsync(owner, email, password)
                : OwnerSeedResult.AlreadyExists;
        }

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "No owner account exists and OwnerSeed:Email / OwnerSeed:Password are not configured; owner tools are unavailable");
            return OwnerSeedResult.NotConfigured;
        }

        if (await users.FindByEmailAsync(email) is not null || await users.FindByNameAsync(email) is not null)
        {
            logger.LogError(
                "Owner seed refused: an account for the configured owner email already exists and will not be promoted. Configure a different OwnerSeed:Email or remove that account");
            return OwnerSeedResult.Refused;
        }

        await db.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                await using IDbContextTransaction transaction =
                    await db.Database.BeginTransactionAsync(cancellationToken);
                if (!await roles.RoleExistsAsync(Roles.Owner))
                {
                    EnsureSuccess(await roles.CreateAsync(new IdentityRole(Roles.Owner)));
                }

                var user = new IdentityUser { UserName = email, Email = email, EmailConfirmed = true, };
                EnsureSuccess(await users.CreateAsync(user, password));
                EnsureSuccess(await users.AddToRoleAsync(user, Roles.Owner));
                await transaction.CommitAsync(cancellationToken);
            });
        logger.LogInformation("Created the owner account");
        return OwnerSeedResult.Created;
    }

    /// <summary>Development convenience: makes the existing owner sign in with the configured email and password.</summary>
    private async Task<OwnerSeedResult> SyncAsync(IdentityUser owner, string email, string password)
    {
        bool emailChanged = !string.Equals(owner.Email, email, StringComparison.OrdinalIgnoreCase);
        if (emailChanged && (await users.FindByEmailAsync(email) ?? await users.FindByNameAsync(email)) is not null)
        {
            logger.LogError(
                "Owner sync refused: another account already uses the configured OwnerSeed:Email; it will not be taken over");
            return OwnerSeedResult.Refused;
        }

        bool passwordMatches = await users.CheckPasswordAsync(owner, password);
        if (!emailChanged && passwordMatches && !await users.IsLockedOutAsync(owner))
        {
            return OwnerSeedResult.AlreadyExists;
        }

        if (emailChanged)
        {
            owner.Email = email;
            owner.UserName = email;
            owner.EmailConfirmed = true;
            EnsureSuccess(await users.UpdateAsync(owner));
        }

        if (!passwordMatches)
        {
            foreach (IPasswordValidator<IdentityUser> validator in users.PasswordValidators)
            {
                EnsureSuccess(await validator.ValidateAsync(users, owner, password));
            }

            if (await users.HasPasswordAsync(owner))
            {
                EnsureSuccess(await users.RemovePasswordAsync(owner));
            }

            EnsureSuccess(await users.AddPasswordAsync(owner, password));
        }

        await users.SetLockoutEndDateAsync(owner, null);
        await users.ResetAccessFailedCountAsync(owner);
        logger.LogWarning("Updated the owner account to match OwnerSeed settings (OwnerSeed:SyncExistingOwner is on)");
        return OwnerSeedResult.Updated;
    }

    private static void EnsureSuccess(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                "Owner seed failed: " + string.Join("; ", result.Errors.Select(error => error.Description)));
        }
    }
}

/// <summary>Startup database work: optional migration followed by owner seeding.</summary>
public class DatabaseInitializer(StoreDbContext db, OwnerSeeder seeder, ILogger<DatabaseInitializer> logger)
{
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        logger.LogInformation(
            "Applying database migrations for {Provider} at {DataSource}",
            db.Database.ProviderName,
            db.Database.GetDbConnection().DataSource);
        await db.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>Seeds the owner if the schema is current; skips (with a warning) when migrations are pending.</summary>
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if ((await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
        {
            logger.LogWarning(
                "Database has pending migrations; run the app with --migrate-database. Owner seeding skipped");
            return;
        }

        await seeder.SeedAsync(cancellationToken);
    }
}