using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.AspNetCore.Identity;
using AirbaseBakery.Core.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AirbaseBakery.Tests;

[Category("Integration")]
[Category("Identity")]
public class OwnerSeedTests
{
    [Test]
    public async Task OwnerIsSeededOnStartupAndSeedingIsIdempotent()
    {
        using var factory = new StoreFactory();
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<IdentityUser> users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        (await users.GetUsersInRoleAsync(Roles.Owner)).Should()
            .ContainSingle()
            .Which.Email.Should()
            .Be(StoreFactory.OwnerEmail);
        (await scope.ServiceProvider.GetRequiredService<OwnerSeeder>().SeedAsync()).Should()
            .Be(OwnerSeedResult.AlreadyExists);
    }

    [Test]
    public void MissingOwnerSeedConfigurationFailsInDevelopment()
    {
        using var factory = new StoreFactory(
            new Dictionary<string, string?> { ["OwnerSeed:Email"] = null, ["OwnerSeed:Password"] = null, });

        Action start = () => factory.CreateBrowser();

        start.Should()
            .Throw<OptionsValidationException>()
            .WithMessage("*OwnerSeed:Email*")
            .And.Message.Should()
            .Contain("OwnerSeed:Password");
    }

    [Test]
    public async Task AnExistingCustomerAccountIsNeverPromoted()
    {
        using var factory = new StoreFactory();
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<IdentityUser> users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        await RemoveSeededOwners(users);
        (await users.CreateAsync(
                new IdentityUser { UserName = "early@example.com", Email = "early@example.com", },
                StoreFactory.CustomerPassword)).Succeeded.Should()
            .BeTrue();

        OwnerSeeder seeder = ActivatorUtilities.CreateInstance<OwnerSeeder>(
            scope.ServiceProvider,
            Options.Create(
                new OwnerSeedOptions { Email = "early@example.com", Password = StoreFactory.OwnerPassword, }));
        (await seeder.SeedAsync()).Should().Be(OwnerSeedResult.Refused);
        (await users.IsInRoleAsync((await users.FindByEmailAsync("early@example.com"))!, Roles.Owner)).Should()
            .BeFalse();
    }

    [Test]
    public async Task WeakSeedPasswordsAreRejected()
    {
        using var factory = new StoreFactory();
        using IServiceScope scope = factory.Services.CreateScope();
        UserManager<IdentityUser> users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        await RemoveSeededOwners(users);
        OwnerSeeder seeder = ActivatorUtilities.CreateInstance<OwnerSeeder>(
            scope.ServiceProvider,
            Options.Create(new OwnerSeedOptions { Email = "owner2@example.com", Password = "weak", }));
        await FluentActions.Awaiting(() => seeder.SeedAsync()).Should().ThrowAsync<InvalidOperationException>();
        (await users.FindByEmailAsync("owner2@example.com")).Should().BeNull();
    }

    [Test]
    public async Task SyncExistingOwnerUpdatesTheOwnersEmailAndPassword()
    {
        using var factory = new StoreFactory();
        using IServiceScope scope = factory.Services.CreateScope();
        IServiceProvider services = scope.ServiceProvider;
        UserManager<IdentityUser> users = services.GetRequiredService<UserManager<IdentityUser>>();

        OwnerSeeder SeederWith(bool sync)
        {
            return new OwnerSeeder(
                services.GetRequiredService<StoreDbContext>(),
                users,
                services.GetRequiredService<RoleManager<IdentityRole>>(),
                Options.Create(
                    new OwnerSeedOptions
                    {
                        Email = "new-owner@example.com", Password = "Changed123!", SyncExistingOwner = sync
                    }),
                NullLogger<OwnerSeeder>.Instance);
        }

        (await SeederWith(false).SeedAsync()).Should().Be(OwnerSeedResult.AlreadyExists, "production never syncs");
        (await SeederWith(true).SeedAsync()).Should().Be(OwnerSeedResult.Updated);

        IdentityUser owner = (await users.GetUsersInRoleAsync(Roles.Owner)).Should().ContainSingle().Subject;
        owner.Email.Should().Be("new-owner@example.com");
        (await users.CheckPasswordAsync(owner, "Changed123!")).Should().BeTrue();
        (await SeederWith(true).SeedAsync()).Should()
            .Be(OwnerSeedResult.AlreadyExists, "nothing to change once they match");
    }

    private static async Task RemoveSeededOwners(UserManager<IdentityUser> users)
    {
        foreach (IdentityUser owner in await users.GetUsersInRoleAsync(Roles.Owner))
        {
            (await users.RemoveFromRoleAsync(owner, Roles.Owner)).Succeeded.Should().BeTrue();
            (await users.DeleteAsync(owner)).Succeeded.Should().BeTrue();
        }
    }
}