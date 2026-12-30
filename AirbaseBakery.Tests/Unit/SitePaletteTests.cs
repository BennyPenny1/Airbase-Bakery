using AirbaseBakery.Core.Email;
using AirbaseBakery.Core.Models;

[TestFixture]
[Category("Unit")]
public class SitePaletteTests
{
    private static SitePalette Colors(string ink, string paper, string accent) => new("x", "X", ink, paper, accent);

    [TestCaseSource(typeof(SitePalette), nameof(SitePalette.BuiltIn))]
    public void BuiltInPalettesAreReadableAsTheyAre(SitePalette palette)
    {
        SitePalette.Contrast(palette.Primary, palette.Surface).Should().BeGreaterThan(7);
        palette.ReadableAccent.Should().Be(SitePalette.Canonical(palette.Accent), "a built-in accent shouldn't need darkening");
    }

    [TestCase("#1E324A", "#F5F3EE", "#B87D3B")]
    [TestCase("#222222", "#FFFFFF", "#FFEE00")]
    [TestCase("#FFFFFF", "#101820", "#403020")]
    public void FaintAccentsAreMovedJustFarEnough(string ink, string paper, string accent)
    {
        SitePalette palette = Colors(ink, paper, accent);

        palette.ReadableAccent.Should().NotBe(accent);
        foreach (string ground in new[] { paper, palette.Panel, palette.AccentPanel })
        {
            SitePalette.IsReadable(palette.ReadableAccent, ground).Should().BeTrue();
            SitePalette.IsReadable(palette.Muted, ground).Should().BeTrue();
        }
    }

    [Test]
    public void ShortAndLowercaseColorsCountAsTheSame() =>
        Colors("#123", "#fff", "#a1b2c3").LooksLike(Colors("#112233", "#FFFFFF", "#A1B2C3")).Should().BeTrue();

    [Test]
    public void EmailsUseTheThemeAndLeaveNoColorNamesBehind()
    {
        SitePalette palette = Colors("#203040", "#FAFAF0", "#803010");
        string html = EmailLayout.Render(
            new EmailLook(null, palette, "Tagline"),
            "Hello",
            EmailLayout.Quote("a", "b") + EmailLayout.Highlight("a", "b", "c", null, "d", isCode: true) + EmailLayout.Button("https://example.com", "Go") +
            EmailLayout.Pickup("a", "b", "c", "d", "https://example.com", "e") + EmailLayout.Highlight("a", "b", "c", "https://example.com", "Pay") +
            EmailLayout.Table([("a", "b")], ("c", "d")),
            "small print");

        html.Should().Contain("#203040").And.Contain("#FAFAF0").And.Contain("#803010").And.NotMatchRegex("%[a-z-]+%");
    }
}
