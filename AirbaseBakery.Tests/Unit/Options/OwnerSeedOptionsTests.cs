using AirbaseBakery.Core.Options;
using Microsoft.Extensions.Options;

[TestFixture]
[Category("Unit")]
public class OwnerSeedOptionsTests
{
    private static ValidateOptionsResult Run(OwnerSeedOptions options) =>
        new OwnerSeedOptionsValidator().Validate(null, options);

    [Test]
    public void ValidCredentialsPass() =>
        Run(new OwnerSeedOptions { Email = "owner@example.com", Password = "OwnerPassword123!", })
            .Succeeded.Should()
            .BeTrue();

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    public void MissingEmailFails(string? email)
    {
        ValidateOptionsResult result = Run(new OwnerSeedOptions { Email = email, Password = "OwnerPassword123!", });

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("OwnerSeed:Email");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    public void MissingPasswordFails(string? password)
    {
        ValidateOptionsResult result = Run(new OwnerSeedOptions { Email = "owner@example.com", Password = password, });

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("OwnerSeed:Password");
    }
}