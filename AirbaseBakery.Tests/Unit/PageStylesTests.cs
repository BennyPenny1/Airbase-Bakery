using System.Text.RegularExpressions;
using AirbaseBakery.Tests.TestSupport;

namespace AirbaseBakery.Tests;

[Category("Unit")]
public class PageStylesTests
{
    /// <summary>
    /// Following a link swaps only the page's body, so styles in its head are missing until a refresh.
    /// </summary>
    [Test]
    public void ThingsArePutInOrderByDraggingNotWithArrows()
    {
        string pages = Path.Combine(SourceTree.Website(), "Pages");
        Directory.EnumerateFiles(pages, "*.cshtml", SearchOption.AllDirectories)
            .Where(file => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), @"&[ud]arr;|[↑↓▲▼]|>\s*Move (up|down)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Select(Path.GetFileName)
            .Should().BeEmpty("DESIGN.md: reordering is a handle on the left and drag and drop, nothing else");
    }

    [Test]
    public void ColorsAreChosenWithTheSharedPicker()
    {
        string pages = Path.Combine(SourceTree.Website(), "Pages");
        Directory.EnumerateFiles(pages, "*.cshtml", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("type=\"color\"", StringComparison.OrdinalIgnoreCase))
            .Select(file => Path.GetRelativePath(pages, file))
            .Should().BeEmpty("DESIGN.md: a color is chosen with Partials/_ColorPicker");
    }

    [Test]
    public void NoPageKeepsStylesInItsHead()
    {
        string pages = Path.Combine(SourceTree.Website(), "Pages");
        Directory.EnumerateFiles(pages, "*.cshtml", SearchOption.AllDirectories)
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"@section Head\s*\{[^@]*<style"))
            .Select(file => Path.GetRelativePath(pages, file))
            .Should().BeEmpty("their styles belong in wwwroot/css/source or the page's .cshtml.css file");
    }
}
