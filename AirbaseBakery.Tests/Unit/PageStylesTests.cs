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
    public void NoPageKeepsStylesInItsHead()
    {
        string pages = Path.Combine(SourceTree.Website(), "Pages");
        Directory.EnumerateFiles(pages, "*.cshtml", SearchOption.AllDirectories)
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"@section Head\s*\{[^@]*<style"))
            .Select(file => Path.GetRelativePath(pages, file))
            .Should().BeEmpty("their styles belong in wwwroot/css/source or the page's .cshtml.css file");
    }
}
