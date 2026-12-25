using AirbaseBakery.Core.Options;

[TestFixture]
[Category("Unit")]
public class StripeOptionsTests
{
    [TestCase("sk_test_secret", "pk_test_public")]
    [TestCase("sk_live_secret", "pk_live_public")]
    [TestCase("rk_live_limited", "pk_live_public")]
    public void MatchingStripeKeyModesAreConfigured(string secretKey, string publishableKey)
    {
        StripeOptions options = ValidOptions(secretKey, publishableKey);

        options.IsConfigured.Should().BeTrue();
    }

    [Test]
    public void MismatchedStripeKeyModesAreNotConfigured()
    {
        StripeOptions options = ValidOptions("sk_test_secret", "pk_live_public");

        options.IsConfigured.Should().BeFalse();
    }

    [Test]
    public void NonHttpsPublicOriginIsNotConfigured()
    {
        StripeOptions options = ValidOptions("sk_test_secret", "pk_test_public");
        options.PublicOrigin = "http://localhost:5000";

        options.IsConfigured.Should().BeFalse();
    }

    private static StripeOptions ValidOptions(string secretKey, string publishableKey) =>
        new()
        {
            SecretKey = secretKey,
            PublishableKey = publishableKey,
            WebhookSecret = "whsec_test",
            PublicOrigin = "https://airbasebakery.example"
        };
}