using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Security;
using AirbaseBakery.Tests.TestSupport;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AirbaseBakery.Tests;

public class OwnerSeedTests
{
    [Test]
    public async Task OwnerIsSeededOnStartupAndSeedingIsIdempotent()
    {
        using var factory = new StoreFactory();
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        (await users.GetUsersInRoleAsync(Roles.Owner)).Should().ContainSingle().Which.Email.Should().Be(StoreFactory.OwnerEmail);
        (await scope.ServiceProvider.GetRequiredService<OwnerSeeder>().SeedAsync()).Should().Be(OwnerSeedResult.AlreadyExists);
    }

    [Test]
    public async Task NothingIsSeededWithoutConfiguration()
    {
        using var factory = new StoreFactory(new() { ["OwnerSeed:Email"] = null, ["OwnerSeed:Password"] = null });
        using var scope = factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<OwnerSeeder>().SeedAsync()).Should().Be(OwnerSeedResult.NotConfigured);
        (await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>().GetUsersInRoleAsync(Roles.Owner)).Should().BeEmpty();
    }

    [Test]
    public async Task AnExistingCustomerAccountIsNeverPromoted()
    {
        using var factory = new StoreFactory(new() { ["OwnerSeed:Email"] = null, ["OwnerSeed:Password"] = null });
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        (await users.CreateAsync(new IdentityUser { UserName = "early@example.com", Email = "early@example.com" }, StoreFactory.CustomerPassword)).Succeeded.Should().BeTrue();

        var seeder = ActivatorUtilities.CreateInstance<OwnerSeeder>(scope.ServiceProvider,
            Microsoft.Extensions.Options.Options.Create(new Core.Options.OwnerSeedOptions { Email = "early@example.com", Password = StoreFactory.OwnerPassword }));
        (await seeder.SeedAsync()).Should().Be(OwnerSeedResult.Refused);
        (await users.IsInRoleAsync((await users.FindByEmailAsync("early@example.com"))!, Roles.Owner)).Should().BeFalse();
    }

    [Test]
    public async Task WeakSeedPasswordsAreRejected()
    {
        using var factory = new StoreFactory(new() { ["OwnerSeed:Email"] = null, ["OwnerSeed:Password"] = null });
        using var scope = factory.Services.CreateScope();
        var seeder = ActivatorUtilities.CreateInstance<OwnerSeeder>(scope.ServiceProvider,
            Microsoft.Extensions.Options.Options.Create(new Core.Options.OwnerSeedOptions { Email = "owner2@example.com", Password = "weak" }));
        await FluentActions.Awaiting(() => seeder.SeedAsync()).Should().ThrowAsync<InvalidOperationException>();
        (await scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>().FindByEmailAsync("owner2@example.com")).Should().BeNull();
    }
}
