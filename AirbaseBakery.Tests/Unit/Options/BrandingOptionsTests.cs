using AirbaseBakery.UI.Infrastructure;
using Microsoft.Extensions.Options;

[TestFixture]
[Category("Unit")]
public class BrandingOptionsTests
{
    private static ValidateOptionsResult Run(BrandingOptions options) =>
        new BrandingOptionsValidator().Validate(null, options);

    private static BrandingOptions Valid() =>
        new()
        {
            Colors = new ThemeColors
            {
                Primary = "#123",
                PrimaryDark = "#123456",
                Accent = "#abc",
                AccentText = "#abcdef",
                Highlight = "#123",
                Sand = "#123456",
                Background = "#abc",
                Text = "#abcdef",
                MutedText = "#123",
                Border = "#123456"
            }
        };

    [Test]
    public void ValidOptionsPass() => Run(Valid()).Succeeded.Should().BeTrue();

    [TestCase("#12")]
    [TestCase("123456")]
    [TestCase("#12345")]
    [TestCase("#12G")]
    public void InvalidHexColorFails(string color)
    {
        BrandingOptions options = Valid();
        options.Colors.Primary = color;

        ValidateOptionsResult result = Run(options);

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("Branding:Colors:Primary");
    }

    [TestCase(nameof(ThemeColors.Primary))]
    [TestCase(nameof(ThemeColors.PrimaryDark))]
    [TestCase(nameof(ThemeColors.Accent))]
    [TestCase(nameof(ThemeColors.AccentText))]
    [TestCase(nameof(ThemeColors.Highlight))]
    [TestCase(nameof(ThemeColors.Sand))]
    [TestCase(nameof(ThemeColors.Background))]
    [TestCase(nameof(ThemeColors.Text))]
    [TestCase(nameof(ThemeColors.MutedText))]
    [TestCase(nameof(ThemeColors.Border))]
    public void MissingRequiredColorFails(string colorName)
    {
        BrandingOptions options = Valid();
        typeof(ThemeColors).GetProperty(colorName)!.SetValue(options.Colors, null);

        ValidateOptionsResult result = Run(options);

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain($"Branding:Colors:{colorName}");
    }
}